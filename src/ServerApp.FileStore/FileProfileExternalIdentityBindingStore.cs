using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TheSingularityWorkshop.Profiles;

namespace ServerApp.FileStore;

/// <summary>
/// Cross-process durable implementation of Profiles' provider-neutral external identity binding store.
/// Authentication and account-link authorization remain the responsibility of the calling host.
/// </summary>
/// <remarks>
/// The append-only journal is hash chained and flushed to stable storage before writes return.
/// A separate exclusive lock file serializes multiple store instances and processes. The hash
/// chain detects accidental/tampered record changes but is not a keyed authenticity mechanism;
/// the host must protect the directory with appropriate filesystem ACLs and backup controls.
/// </remarks>
public sealed class FileProfileExternalIdentityBindingStore : IProfileExternalIdentityBindingStore
{
    private const int MaximumRecordBytes = 16 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string _directory;
    private readonly string _journalPath;
    private readonly string _lockPath;
    private readonly SemaphoreSlim _localGate = new(1, 1);

    public FileProfileExternalIdentityBindingStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _directory = Path.GetFullPath(directoryPath);
        _journalPath = Path.Combine(_directory, "profile-external-identities.jsonl");
        _lockPath = Path.Combine(_directory, "profile-external-identities.lock");
    }

    public async ValueTask<bool> TryAddAsync(
        ProfileExternalIdentityBinding binding,
        CancellationToken cancellationToken = default)
    {
        ValidateBinding(binding);
        await _localGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_directory);
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var state = Replay();
            var key = Key(binding.ExternalIdentity);
            if (state.Bindings.ContainsKey(key))
                return false;

            var record = CreateRecord(
                state.NextSequence,
                "add",
                binding.ExternalIdentity.Issuer,
                binding.ExternalIdentity.Subject,
                binding.ProfileId.Value,
                state.PreviousHash);
            Append(record);
            return true;
        }
        finally
        {
            _localGate.Release();
        }
    }

    public async ValueTask<ProfileExternalIdentityBinding?> FindByExternalIdentityAsync(
        ExternalIdentityReference externalIdentity,
        CancellationToken cancellationToken = default)
    {
        ValidateExternalIdentity(externalIdentity);
        await _localGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_directory);
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var state = Replay();
            return state.Bindings.TryGetValue(Key(externalIdentity), out var profileId)
                ? new ProfileExternalIdentityBinding(profileId, externalIdentity)
                : null;
        }
        finally
        {
            _localGate.Release();
        }
    }

    public async ValueTask<IReadOnlyList<ProfileExternalIdentityBinding>> FindByProfileAsync(
        ProfileId profileId,
        CancellationToken cancellationToken = default)
    {
        if (profileId == default)
            throw new ArgumentException("A profile ID must be initialized.", nameof(profileId));
        await _localGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_directory);
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var state = Replay();
            return state.Bindings
                .Where(pair => pair.Value == profileId)
                .OrderBy(pair => pair.Key.Issuer, StringComparer.Ordinal)
                .ThenBy(pair => pair.Key.Subject, StringComparer.Ordinal)
                .Select(pair => new ProfileExternalIdentityBinding(
                    profileId, new ExternalIdentityReference(pair.Key.Issuer, pair.Key.Subject)))
                .ToArray();
        }
        finally
        {
            _localGate.Release();
        }
    }

    public async ValueTask<bool> RemoveAsync(
        ExternalIdentityReference externalIdentity,
        CancellationToken cancellationToken = default)
    {
        ValidateExternalIdentity(externalIdentity);
        await _localGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(_directory);
            await using var fileLock = await AcquireFileLockAsync(cancellationToken).ConfigureAwait(false);
            var state = Replay();
            if (!state.Bindings.TryGetValue(Key(externalIdentity), out var profileId))
                return false;

            var record = CreateRecord(
                state.NextSequence,
                "remove",
                externalIdentity.Issuer,
                externalIdentity.Subject,
                profileId.Value,
                state.PreviousHash);
            Append(record);
            return true;
        }
        finally
        {
            _localGate.Release();
        }
    }

    private ReplayState Replay()
    {
        var bindings = new Dictionary<IdentityKey, ProfileId>();
        if (!File.Exists(_journalPath))
            return new ReplayState(bindings, 1, new string('0', 64));

        var bytes = File.ReadAllBytes(_journalPath);
        if (bytes.Length == 0)
            return new ReplayState(bindings, 1, new string('0', 64));
        if (bytes[^1] != (byte)'\n')
            throw new InvalidDataException("External identity journal ends with a torn or incomplete record.");

        var offset = 0;
        long expectedSequence = 1;
        var previousHash = new string('0', 64);
        while (offset < bytes.Length)
        {
            var newline = Array.IndexOf(bytes, (byte)'\n', offset);
            if (newline < 0)
                throw new InvalidDataException("External identity journal contains an unterminated record.");
            var length = newline - offset;
            if (length is <= 0 or > MaximumRecordBytes)
                throw new InvalidDataException("External identity journal record is empty or oversized.");

            var recordBytes = bytes.AsSpan(offset, length);
            ExternalIdentityJournalRecord record;
            try
            {
                record = JsonSerializer.Deserialize<ExternalIdentityJournalRecord>(recordBytes, JsonOptions)
                    ?? throw new InvalidDataException("External identity journal record is null.");
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException("External identity journal contains malformed JSON.", exception);
            }

            ValidateRecord(record, expectedSequence, previousHash);
            var key = new IdentityKey(record.Issuer, record.Subject);
            var profileId = new ProfileId(record.ProfileId);
            if (record.Operation == "add")
            {
                if (!bindings.TryAdd(key, profileId))
                    throw new InvalidDataException("External identity journal attempts to bind one issuer/subject more than once.");
            }
            else if (record.Operation == "remove")
            {
                if (!bindings.TryGetValue(key, out var existing) || existing != profileId)
                    throw new InvalidDataException("External identity journal removes a missing or differently bound identity.");
                bindings.Remove(key);
            }
            else
            {
                throw new InvalidDataException("External identity journal contains an unknown operation.");
            }

            previousHash = record.RecordHash;
            expectedSequence++;
            offset = newline + 1;
        }

        return new ReplayState(bindings, expectedSequence, previousHash);
    }

    private void Append(ExternalIdentityJournalRecord record)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
        if (bytes.Length is <= 0 or > MaximumRecordBytes)
            throw new InvalidDataException("External identity journal record exceeds the configured size limit.");

        using var stream = new FileStream(
            _journalPath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 4096,
            FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.WriteByte((byte)'\n');
        stream.Flush(flushToDisk: true);
    }

    private async Task<FileStream> AcquireFileLockAsync(CancellationToken cancellationToken)
    {
        const int maximumAttempts = 200;
        for (var attempt = 0; attempt < maximumAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (attempt + 1 < maximumAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(25), cancellationToken).ConfigureAwait(false);
            }
        }

        throw new TimeoutException("Timed out acquiring the external identity journal lock.");
    }

    private static ExternalIdentityJournalRecord CreateRecord(
        long sequence,
        string operation,
        string issuer,
        string subject,
        Guid profileId,
        string previousHash)
    {
        var occurredAt = DateTimeOffset.UtcNow;
        var hash = ComputeHash(sequence, operation, issuer, subject, profileId, occurredAt, previousHash);
        return new ExternalIdentityJournalRecord(
            1, sequence, operation, issuer, subject, profileId, occurredAt, previousHash, hash);
    }

    private static void ValidateRecord(
        ExternalIdentityJournalRecord record,
        long expectedSequence,
        string expectedPreviousHash)
    {
        if (record.SchemaVersion != 1 || record.Sequence != expectedSequence ||
            record.Operation is not ("add" or "remove") ||
            record.ProfileId == Guid.Empty ||
            !string.Equals(record.PreviousHash, expectedPreviousHash, StringComparison.Ordinal) ||
            record.OccurredAtUtc == default ||
            !IsValidIdentityParts(record.Issuer, record.Subject) ||
            record.RecordHash is not { Length: 64 } ||
            !record.RecordHash.All(Uri.IsHexDigit))
            throw new InvalidDataException("External identity journal record metadata is invalid or out of order.");

        var expectedHash = ComputeHash(
            record.Sequence, record.Operation, record.Issuer, record.Subject,
            record.ProfileId, record.OccurredAtUtc, record.PreviousHash);
        if (!CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(expectedHash), Convert.FromHexString(record.RecordHash)))
            throw new InvalidDataException("External identity journal hash-chain validation failed.");
    }

    private static string ComputeHash(
        long sequence,
        string operation,
        string issuer,
        string subject,
        Guid profileId,
        DateTimeOffset occurredAtUtc,
        string previousHash)
    {
        var canonical = string.Join("\n",
            "profile-external-identity-binding.v1",
            sequence.ToString(System.Globalization.CultureInfo.InvariantCulture),
            operation,
            issuer,
            subject,
            profileId.ToString("D"),
            occurredAtUtc.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
            previousHash);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    private static void ValidateBinding(ProfileExternalIdentityBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        if (binding.ProfileId == default)
            throw new ArgumentException("A profile ID must be initialized.", nameof(binding));
        ValidateExternalIdentity(binding.ExternalIdentity);
    }

    private static void ValidateExternalIdentity(ExternalIdentityReference identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        if (!IsValidIdentityParts(identity.Issuer, identity.Subject))
            throw new ArgumentException("External identity issuer/subject is invalid or outside the configured bounds.", nameof(identity));
    }

    private static bool IsValidIdentityParts(string? issuer, string? subject)
        => issuer is { Length: > 0 and <= 2048 } &&
            subject is { Length: > 0 and <= 512 } &&
            !issuer.Any(char.IsControl) && !subject.Any(char.IsControl);

    private static IdentityKey Key(ExternalIdentityReference identity)
        => new(identity.Issuer, identity.Subject);

    private sealed record ReplayState(
        Dictionary<IdentityKey, ProfileId> Bindings,
        long NextSequence,
        string PreviousHash);

    private readonly record struct IdentityKey(string Issuer, string Subject);

    private sealed record ExternalIdentityJournalRecord(
        int SchemaVersion,
        long Sequence,
        string Operation,
        string Issuer,
        string Subject,
        Guid ProfileId,
        DateTimeOffset OccurredAtUtc,
        string PreviousHash,
        string RecordHash);
}
