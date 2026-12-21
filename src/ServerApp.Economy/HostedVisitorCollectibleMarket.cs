using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TheSingularityWorkshop.Economy;

namespace ServerApp.Economy;

/// <summary>
/// Host projection of Bunnies' RabbitFootCollectible plus the seller account resolved by
/// the authenticated host. It deliberately contains no visitor-session identifier.
/// </summary>
public sealed record HostAuthorizedVisitorCollectibleAward
{
    public HostAuthorizedVisitorCollectibleAward(
        string collectibleId,
        string worldId,
        long sourceRabbitId,
        long sourceWorldRevision,
        long sourceSimulationTick,
        string activityId,
        string sourceRevision,
        EconomyEntityId seller,
        Guid sellerAccountId,
        DateTimeOffset awardedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collectibleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(worldId);
        ArgumentException.ThrowIfNullOrWhiteSpace(activityId);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRevision);
        if (sourceRabbitId <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceRabbitId));
        if (sourceWorldRevision < 0)
            throw new ArgumentOutOfRangeException(nameof(sourceWorldRevision));
        if (sourceSimulationTick < 0)
            throw new ArgumentOutOfRangeException(nameof(sourceSimulationTick));
        if (seller.Value == Guid.Empty)
            throw new ArgumentException("A host-resolved seller identity is required.", nameof(seller));
        if (sellerAccountId == Guid.Empty)
            throw new ArgumentException("A host-resolved seller account is required.", nameof(sellerAccountId));

        CollectibleId = collectibleId.Trim();
        WorldId = worldId.Trim();
        SourceRabbitId = sourceRabbitId;
        SourceWorldRevision = sourceWorldRevision;
        SourceSimulationTick = sourceSimulationTick;
        ActivityId = activityId.Trim();
        SourceRevision = sourceRevision.Trim();
        Seller = seller;
        SellerAccountId = sellerAccountId;
        AwardedAt = awardedAt;
    }

    public string CollectibleId { get; }
    public string WorldId { get; }
    public long SourceRabbitId { get; }
    public long SourceWorldRevision { get; }
    public long SourceSimulationTick { get; }
    public string ActivityId { get; }
    public string SourceRevision { get; }
    public EconomyEntityId Seller { get; }
    public Guid SellerAccountId { get; }
    public DateTimeOffset AwardedAt { get; }
}

/// <summary>
/// ServerApp host adapter from a host-authorized Bunnies collectible event into Economy's
/// provenance-aware one-time market. The host must authorize registration and confirm
/// inventory custody before sale; this adapter does not authenticate a visitor itself.
/// </summary>
public sealed class HostedVisitorCollectibleMarket
{
    private readonly object _sync = new();
    private readonly VisitorCollectibleMarket _market;
    private readonly string _catalogCurrencyCode;
    private readonly Dictionary<string, RegisteredAward> _awards = new(StringComparer.Ordinal);

    public HostedVisitorCollectibleMarket(
        SimulationLedger ledger,
        Guid marketAccountId,
        EconomyEntityId marketplace,
        SimulatedCurrencyId currencyId,
        string catalogCurrencyCode)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        var normalizedCode = new Money(0m, catalogCurrencyCode).Currency;
        _market = new VisitorCollectibleMarket(ledger, marketAccountId, marketplace, currencyId);
        _catalogCurrencyCode = normalizedCode;
    }

    /// <summary>
    /// Registers a collectible only after the trusted host has authorized the award.
    /// Exact registration retries are harmless; changed payloads under the same award ID fail.
    /// </summary>
    public void RegisterAward(
        HostAuthorizedVisitorCollectibleAward award,
        SimulatedAmount askingPrice,
        bool hostAuthorized)
    {
        ArgumentNullException.ThrowIfNull(award);
        if (!hostAuthorized)
            throw new InvalidOperationException("The host did not authorize this collectible award.");
        if (askingPrice.Value <= 0m)
            throw new ArgumentOutOfRangeException(nameof(askingPrice));
        if (askingPrice.CurrencyId != _market.CurrencyId)
            throw new InvalidOperationException("The collectible quote must use the hosted market currency.");
        if (!StringComparer.Ordinal.Equals(award.ActivityId, "return-visit-rabbit-conversion"))
            throw new InvalidOperationException("The collectible source activity is not an approved Bunnies conversion.");

        lock (_sync)
        {
            var fingerprint = new AwardFingerprint(award, askingPrice);
            if (_awards.TryGetValue(award.CollectibleId, out var previous))
            {
                if (previous.Fingerprint != fingerprint)
                    throw new InvalidOperationException("A collectible award ID was reused with changed source or seller data.");
                return;
            }

            var provenance = new VisitorCollectibleProvenance(
                award.CollectibleId,
                "singularity-bunnies",
                award.ActivityId,
                award.SourceRevision,
                award.AwardedAt,
                sourceInstanceId: award.WorldId,
                sourceEntityId: award.SourceRabbitId.ToString(CultureInfo.InvariantCulture),
                sourceWorldRevision: award.SourceWorldRevision,
                sourceSimulationTick: award.SourceSimulationTick);

            var item = new CommerceItem(
                StableItemId(award.CollectibleId),
                award.Seller,
                "Rabbit's Foot",
                new Money(askingPrice.Value, _catalogCurrencyCode),
                kind: CommerceProductKind.Physical,
                description: "A fictional folklore-inspired keepsake from the Bunnies field station.",
                category: "Bunnies Collectible",
                tags: ["bunnies", "collectible", "folklore"],
                catalogState: CommerceCatalogEntryState.Active);

            _market.RegisterCollectible(item, award.SellerAccountId, askingPrice, provenance);
            _awards.Add(award.CollectibleId, new RegisteredAward(fingerprint, item.Id));
        }
    }

    /// <summary>
    /// Settles a sale only after the host confirms that the visitor has custody of the item.
    /// The Economy purchase/ledger receipt is returned unchanged inside the sale receipt.
    /// </summary>
    public VisitorCollectibleSaleReceipt Sell(
        Guid operationId,
        string collectibleId,
        bool custodyConfirmed,
        DateTimeOffset occurredAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collectibleId);
        if (!custodyConfirmed)
            throw new InvalidOperationException("The host has not confirmed collectible custody.");

        lock (_sync)
        {
            if (!_awards.TryGetValue(collectibleId, out var registered))
                throw new KeyNotFoundException($"Collectible award '{collectibleId}' is not registered.");
            return _market.Sell(operationId, registered.ItemId, occurredAt);
        }
    }

    public bool IsAvailable(string collectibleId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collectibleId);
        lock (_sync)
            return _awards.TryGetValue(collectibleId, out var registered) &&
                   _market.IsAvailable(registered.ItemId);
    }

    private static CommerceItemId StableItemId(string collectibleId)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("visitor-collectible:" + collectibleId));
        return new CommerceItemId(new Guid(digest.AsSpan(0, 16)));
    }

    private sealed record AwardFingerprint(
        HostAuthorizedVisitorCollectibleAward Award,
        SimulatedAmount AskingPrice);

    private sealed record RegisteredAward(AwardFingerprint Fingerprint, CommerceItemId ItemId);
}
