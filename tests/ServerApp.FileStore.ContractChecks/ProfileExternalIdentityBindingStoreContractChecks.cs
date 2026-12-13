using ServerApp.FileStore;
using TheSingularityWorkshop.Profiles;

internal static class ProfileExternalIdentityBindingStoreContractChecks
{
    public static async Task RunAsync()
    {
        await PersistsUniqueBindingsAcrossRestart();
        await RemovesBindingsWithDurableTombstones();
        await ArbitratesConcurrentAddsAcrossStoreInstances();
        await FailsClosedOnJournalTampering();
        await KeepsIssuerAndSubjectAsCompositeIdentity();
        await FailsClosedOnIncompleteTail();
    }

    private static async Task PersistsUniqueBindingsAcrossRestart()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileProfileExternalIdentityBindingStore(directory.Path);
        var profileId = ProfileId.New();
        var external = new ExternalIdentityReference("https://issuer.example", "subject-001");
        var binding = new ProfileExternalIdentityBinding(profileId, external);

        Assert(await store.TryAddAsync(binding), "The first external identity binding was not inserted.");
        Assert(!await store.TryAddAsync(binding), "The same issuer/subject was bound twice.");
        var byExternal = await store.FindByExternalIdentityAsync(external);
        Assert(byExternal == binding, "Lookup by external identity did not return the exact profile binding.");
        var byProfile = await store.FindByProfileAsync(profileId);
        Assert(byProfile.Count == 1 && byProfile[0] == binding,
            "Lookup by ProfileId did not return the registered external identity.");

        var reopened = new FileProfileExternalIdentityBindingStore(directory.Path);
        Assert(await reopened.FindByExternalIdentityAsync(external) == binding,
            "The external identity binding did not survive a store restart.");
    }

    private static async Task RemovesBindingsWithDurableTombstones()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileProfileExternalIdentityBindingStore(directory.Path);
        var external = new ExternalIdentityReference("https://issuer.example", "subject-remove");
        var binding = new ProfileExternalIdentityBinding(ProfileId.New(), external);
        Assert(await store.TryAddAsync(binding), "The binding could not be created.");
        Assert(await store.RemoveAsync(external), "The existing binding was not removed.");
        Assert(!await store.RemoveAsync(external), "Removing a missing binding did not return false.");
        Assert(await store.FindByExternalIdentityAsync(external) is null,
            "A removed external identity still resolves to a profile.");
        Assert(await new FileProfileExternalIdentityBindingStore(directory.Path)
            .FindByExternalIdentityAsync(external) is null,
            "The removal tombstone did not survive a store restart.");
    }

    private static async Task ArbitratesConcurrentAddsAcrossStoreInstances()
    {
        using var directory = new TemporaryDirectory();
        var first = new FileProfileExternalIdentityBindingStore(directory.Path);
        var second = new FileProfileExternalIdentityBindingStore(directory.Path);
        var external = new ExternalIdentityReference("https://issuer.example", "subject-race");
        var firstBinding = new ProfileExternalIdentityBinding(ProfileId.New(), external);
        var secondBinding = new ProfileExternalIdentityBinding(ProfileId.New(), external);

        var results = await Task.WhenAll(
            first.TryAddAsync(firstBinding).AsTask(),
            second.TryAddAsync(secondBinding).AsTask());
        Assert(results.Count(value => value) == 1,
            "Concurrent store instances both claimed the same external identity.");
        var persisted = await first.FindByExternalIdentityAsync(external);
        Assert(persisted is not null &&
            (persisted.ProfileId == firstBinding.ProfileId || persisted.ProfileId == secondBinding.ProfileId),
            "The concurrent insert winner was not durably recorded.");
    }

    private static async Task FailsClosedOnJournalTampering()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileProfileExternalIdentityBindingStore(directory.Path);
        var external = new ExternalIdentityReference("https://issuer.example", "subject-tamper");
        Assert(await store.TryAddAsync(new ProfileExternalIdentityBinding(ProfileId.New(), external)),
            "The test binding could not be created.");
        var journal = Path.Combine(directory.Path, "profile-external-identities.jsonl");
        var bytes = await File.ReadAllBytesAsync(journal);
        var index = Array.IndexOf(bytes, (byte)'s');
        Assert(index >= 0, "The expected issuer byte was not found.");
        bytes[index] = (byte)'x';
        await File.WriteAllBytesAsync(journal, bytes);

        await AssertThrows<InvalidDataException>(
            () => store.FindByExternalIdentityAsync(external).AsTask(),
            "A modified journal record was accepted.");
    }

    private static async Task KeepsIssuerAndSubjectAsCompositeIdentity()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileProfileExternalIdentityBindingStore(directory.Path);
        var profileId = ProfileId.New();
        var first = new ExternalIdentityReference("https://issuer-a.example", "shared-subject");
        var second = new ExternalIdentityReference("https://issuer-b.example", "shared-subject");

        Assert(await store.TryAddAsync(new ProfileExternalIdentityBinding(profileId, first)),
            "The first issuer-qualified identity was not inserted.");
        Assert(await store.TryAddAsync(new ProfileExternalIdentityBinding(profileId, second)),
            "The same subject from a distinct issuer was incorrectly treated as a duplicate.");
        var bindings = await store.FindByProfileAsync(profileId);
        Assert(bindings.Count == 2 &&
               bindings.Any(binding => binding.ExternalIdentity == first) &&
               bindings.Any(binding => binding.ExternalIdentity == second),
            "A profile did not retain both provider-qualified external identities.");
    }

    private static async Task FailsClosedOnIncompleteTail()
    {
        using var directory = new TemporaryDirectory();
        var store = new FileProfileExternalIdentityBindingStore(directory.Path);
        var external = new ExternalIdentityReference("https://issuer.example", "subject-torn");
        Assert(await store.TryAddAsync(new ProfileExternalIdentityBinding(ProfileId.New(), external)),
            "The initial identity binding could not be created.");
        var journal = Path.Combine(directory.Path, "profile-external-identities.jsonl");
        await File.AppendAllTextAsync(journal, "{\\"schemaVersion\\":");

        await AssertThrows<InvalidDataException>(
            () => store.FindByExternalIdentityAsync(external).AsTask(),
            "An incomplete final identity record was silently accepted or discarded.");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static async Task AssertThrows<TException>(Func<Task> action, string message)
        where TException : Exception
    {
        try { await action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(message);
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "ServerApp.ProfileIdentity." + Guid.NewGuid().ToString("N"));
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (DirectoryNotFoundException) { }
        }
    }
}
