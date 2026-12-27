using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ServerApp.Core;

/// <summary>
/// Signs opaque continuation cursors for the lifetime of this process. Cursors are portable
/// between store instances in the same process, but deliberately expire across process restarts.
/// </summary>
internal sealed class AggregateHistoryCursorCodec
{
    private sealed record CursorPayload(
        string ProcessInstance,
        string Scope,
        string AggregateType,
        string AggregateId,
        long NextEventIndex,
        long RetentionEpoch,
        long ExpiresAtUtcTicks);

    private static readonly byte[] ProcessSecret = RandomNumberGenerator.GetBytes(32);
    private static readonly string ProcessInstance = Guid.NewGuid().ToString("N");
    private static readonly TimeSpan CursorLifetime = TimeSpan.FromMinutes(15);

    private readonly TimeProvider _timeProvider;

    public AggregateHistoryCursorCodec(TimeProvider? timeProvider = null) =>
        _timeProvider = timeProvider ?? TimeProvider.System;

    public string Create(AggregateKey key, long nextEventIndex, long retentionEpoch)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (nextEventIndex < 0) throw new ArgumentOutOfRangeException(nameof(nextEventIndex));
        if (retentionEpoch <= 0) throw new ArgumentOutOfRangeException(nameof(retentionEpoch));

        var payload = new CursorPayload(
            ProcessInstance,
            key.Scope,
            key.AggregateType,
            key.AggregateId,
            nextEventIndex,
            retentionEpoch,
            (_timeProvider.GetUtcNow() + CursorLifetime).UtcDateTime.Ticks);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        var signature = HMACSHA256.HashData(ProcessSecret, bytes);
        return Base64UrlEncode(bytes) + "." + Base64UrlEncode(signature);
    }

    public AggregateHistoryPageStatus TryRead(
        string cursor,
        AggregateKey key,
        long currentRetentionEpoch,
        out long nextEventIndex)
    {
        nextEventIndex = 0;
        if (string.IsNullOrWhiteSpace(cursor) || cursor.Length > 8192)
            return AggregateHistoryPageStatus.CursorInvalid;

        var separator = cursor.IndexOf('.');
        if (separator <= 0 || separator != cursor.LastIndexOf('.') || separator == cursor.Length - 1)
            return AggregateHistoryPageStatus.CursorInvalid;

        byte[] payloadBytes;
        byte[] suppliedSignature;
        try
        {
            payloadBytes = Base64UrlDecode(cursor[..separator]);
            suppliedSignature = Base64UrlDecode(cursor[(separator + 1)..]);
        }
        catch (FormatException)
        {
            return AggregateHistoryPageStatus.CursorInvalid;
        }

        if (suppliedSignature.Length != 32)
            return AggregateHistoryPageStatus.CursorInvalid;

        CursorPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<CursorPayload>(payloadBytes);
        }
        catch (JsonException)
        {
            return AggregateHistoryPageStatus.CursorInvalid;
        }

        if (payload is null || payload.NextEventIndex < 0 || payload.RetentionEpoch <= 0)
            return AggregateHistoryPageStatus.CursorInvalid;

        // Cursors are intentionally process-scoped. A process restart invalidates outstanding
        // cursors explicitly; callers can restart from the first retained page.
        if (!string.Equals(payload.ProcessInstance, ProcessInstance, StringComparison.Ordinal) ||
            payload.ExpiresAtUtcTicks <= _timeProvider.GetUtcNow().UtcDateTime.Ticks)
            return AggregateHistoryPageStatus.CursorExpired;

        var expectedSignature = HMACSHA256.HashData(ProcessSecret, payloadBytes);
        if (!CryptographicOperations.FixedTimeEquals(expectedSignature, suppliedSignature))
            return AggregateHistoryPageStatus.CursorInvalid;

        if (!string.Equals(payload.Scope, key.Scope, StringComparison.Ordinal) ||
            !string.Equals(payload.AggregateType, key.AggregateType, StringComparison.Ordinal) ||
            !string.Equals(payload.AggregateId, key.AggregateId, StringComparison.Ordinal))
            return AggregateHistoryPageStatus.CursorInvalid;

        if (payload.RetentionEpoch != currentRetentionEpoch)
            return AggregateHistoryPageStatus.RetentionGap;

        nextEventIndex = payload.NextEventIndex;
        return AggregateHistoryPageStatus.Success;
    }

    private static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var base64 = value.Replace('-', '+').Replace('_', '/');
        base64 += new string('=', (4 - base64.Length % 4) % 4);
        return Convert.FromBase64String(base64);
    }
}
