using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using ServerApp.ExecutionHost;

internal static class RepositoryLlmJournalProcessContractChecks
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-30T00:00:00Z");
    private const string Repository = "owner/process-proof";
    private static readonly ConcurrentDictionary<int, (Task<string> Output, Task<string> Error)> ChildStreams = new();

    public static bool TryRunChild(string[] args, out int exitCode)
    {
        exitCode = 0;
        if (args.Length == 0 || args[0] != "--journal-child")
            return false;

        try
        {
            var action = args[1];
            var path = args[2];
            var repository = args[3];
            switch (action)
            {
                case "start":
                    new JsonlRepositoryLlmLifecycleJournal(path)
                        .StartDevelopment(repository, Now.AddMinutes(1));
                    return true;
                case "start-with-attempt-signal":
                    File.WriteAllText(args[4], "attempting");
                    new JsonlRepositoryLlmLifecycleJournal(path)
                        .StartDevelopment(repository, Now.AddMinutes(1));
                    return true;
                case "read":
                    _ = new JsonlRepositoryLlmLifecycleJournal(path).Get(repository);
                    return true;
                case "append-and-exit":
                    new JsonlRepositoryLlmLifecycleJournal(path)
                        .StartDevelopment(repository, Now.AddMinutes(1));
                    Environment.Exit(0);
                    return true;
                case "hold-lock":
                    using (new FileStream(path + ".lock", FileMode.OpenOrCreate,
                        FileAccess.ReadWrite, FileShare.None))
                    {
                        File.WriteAllText(args[4], "ready");
                        var deadline = Stopwatch.StartNew();
                        while (!File.Exists(args[5]) && deadline.Elapsed < TimeSpan.FromSeconds(20))
                            Thread.Sleep(10);
                        if (!File.Exists(args[5]))
                            throw new TimeoutException("Parent did not release the lock-holder process.");
                    }
                    return true;
                default:
                    throw new ArgumentException("Unknown journal child action: " + action);
            }
        }
        catch (InvalidOperationException)
        {
            exitCode = 20;
            return true;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine(exception);
            exitCode = 22;
            return true;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            exitCode = 21;
            return true;
        }
    }

    public static void Run()
    {
        RaceIndependentProcesses();
        RecoverAfterDurableProcessExit();
        RecoverAfterLockHolderCrash();
        LockAcquisitionTimeoutFailsClosed();
    }

    private static void RaceIndependentProcesses()
    {
        var root = NewRoot();
        try
        {
            var path = Path.Combine(root, "race.jsonl");
            var journal = new JsonlRepositoryLlmLifecycleJournal(path);
            journal.InitializeDormant(Repository, Now);

            using var first = StartChild("start", path, Repository);
            using var second = StartChild("start", path, Repository);
            Assert(first.WaitForExit(15000), "first competing process did not finish within the bound");
            Assert(second.WaitForExit(15000), "second competing process did not finish within the bound");

            var exitCodes = new[] { first.ExitCode, second.ExitCode }.Order().ToArray();
            Assert(exitCodes.SequenceEqual(new[] { 0, 20 }),
                "exactly one independent process must win the Dormant-to-Developing transition");
            var final = new JsonlRepositoryLlmLifecycleJournal(path).Get(Repository);
            Assert(final.State == RepositoryLlmState.Developing && final.Revision == 2,
                "process race must leave exactly one valid durable transition");
            Assert(File.ReadAllLines(path).Length == 2,
                "process race must append exactly two complete JSONL records");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void RecoverAfterDurableProcessExit()
    {
        var root = NewRoot();
        try
        {
            var path = Path.Combine(root, "restart.jsonl");
            new JsonlRepositoryLlmLifecycleJournal(path).InitializeDormant(Repository, Now);
            using var child = StartChild("append-and-exit", path, Repository);
            Assert(child.WaitForExit(15000) && child.ExitCode == 0,
                "child process did not exit successfully after its durable append. " + Diagnostics(child));

            var replayed = new JsonlRepositoryLlmLifecycleJournal(path).Get(Repository);
            Assert(replayed.State == RepositoryLlmState.Developing && replayed.Revision == 2,
                "a new process must replay the exact durable transition after process exit");
            using var duplicate = StartChild("start", path, Repository);
            Assert(duplicate.WaitForExit(15000) && duplicate.ExitCode == 20,
                "a restarted process must reject an illegal duplicate transition. " + Diagnostics(duplicate));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void RecoverAfterLockHolderCrash()
    {
        var root = NewRoot();
        try
        {
            var path = Path.Combine(root, "crash.jsonl");
            new JsonlRepositoryLlmLifecycleJournal(path).InitializeDormant(Repository, Now);
            var ready = Path.Combine(root, "lock-held");
            var release = Path.Combine(root, "release-lock");
            var attempting = Path.Combine(root, "contender-attempting");
            using var holder = StartChild("hold-lock", path, Repository, ready, release);
            WaitForFile(ready, TimeSpan.FromSeconds(10));

            using var contender = StartChild("start-with-attempt-signal", path, Repository, attempting);
            WaitForFile(attempting, TimeSpan.FromSeconds(5));
            Assert(!contender.WaitForExit(250),
                "a competing process must remain blocked after signaling its lock-acquisition attempt. " + Diagnostics(contender));

            holder.Kill(entireProcessTree: true);
            Assert(holder.WaitForExit(10000), "lock-holder process did not terminate");
            Assert(contender.WaitForExit(15000) && contender.ExitCode == 0,
                "a new process must acquire the OS-released lock and complete after holder death");

            var final = new JsonlRepositoryLlmLifecycleJournal(path).Get(Repository);
            Assert(final.State == RepositoryLlmState.Developing && final.Revision == 2,
                "lock-holder crash recovery must preserve a valid, replayable journal");
            Assert(File.ReadAllLines(path).Length == 2,
                "lock-holder crash recovery must not corrupt or duplicate journal records");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void LockAcquisitionTimeoutFailsClosed()
    {
        var root = NewRoot();
        try
        {
            var path = Path.Combine(root, "timeout.jsonl");
            new JsonlRepositoryLlmLifecycleJournal(path).InitializeDormant(Repository, Now);
            var originalBytes = File.ReadAllBytes(path);
            var ready = Path.Combine(root, "timeout-lock-held");
            var release = Path.Combine(root, "release-timeout-lock");
            using var holder = StartChild("hold-lock", path, Repository, ready, release);
            WaitForFile(ready, TimeSpan.FromSeconds(10));

            using var contender = StartChild("read", path, Repository);
            Assert(contender.WaitForExit(15000),
                "journal access did not fail within the documented ten-second lock timeout");
            Assert(contender.ExitCode == 22,
                "lock contention must surface as an IOException rather than succeed or mutate state");
            Assert(File.ReadAllBytes(path).SequenceEqual(originalBytes),
                "lock timeout must leave the durable journal byte-for-byte unchanged");

            File.WriteAllText(release, "release");
            Assert(holder.WaitForExit(10000) && holder.ExitCode == 0,
                "lock holder did not exit cleanly after the timeout assertion");
            var recovered = new JsonlRepositoryLlmLifecycleJournal(path).Get(Repository);
            Assert(recovered.State == RepositoryLlmState.Dormant && recovered.Revision == 1,
                "journal access must recover after lock release without a partial transition");
            Assert(File.ReadAllBytes(path).SequenceEqual(originalBytes),
                "post-timeout recovery must not append an unintended record");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static Process StartChild(string action, string path, string repository, params string[] extra)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--journal-child");
        start.ArgumentList.Add(action);
        start.ArgumentList.Add(path);
        start.ArgumentList.Add(repository);
        foreach (var value in extra)
            start.ArgumentList.Add(value);
        var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start journal child process.");
        ChildStreams[process.Id] = (process.StandardOutput.ReadToEndAsync(), process.StandardError.ReadToEndAsync());
        return process;
    }

    private static string Diagnostics(Process process)
    {
        if (!process.HasExited)
            return $"Child process {process.Id} is still running.";
        if (!ChildStreams.TryGetValue(process.Id, out var streams))
            return $"No captured output is available for child process {process.Id}.";
        return $"Child stdout: {streams.Output.GetAwaiter().GetResult()} Child stderr: {streams.Error.GetAwaiter().GetResult()}";
    }

    private static void WaitForFile(string path, TimeSpan timeout)
    {
        var timer = Stopwatch.StartNew();
        while (!File.Exists(path) && timer.Elapsed < timeout)
            Thread.Sleep(10);
        Assert(File.Exists(path), "child process did not signal the lock-held handshake");
    }

    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "serverapp-journal-process-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
