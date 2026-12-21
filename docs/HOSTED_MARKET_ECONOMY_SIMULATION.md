# Hosted Market-Economy Simulation

**Maturity: implemented; the market event-distribution proof and Bunnies collectible host adapter are covered by ServerApp contract checks.** This is a ServerApp-hosted integration layer over Economy's authoritative ledger and purchase APIs.

## Ownership boundaries

- **Economy** owns the simulated currency, accounts, ledger operations, event semantics, balances, and authoritative ledger receipts.
- **ServerApp.Core** owns host-neutral participant registration, message validation, deterministic virtual-time delivery, and fabric tracing. It has no Economy dependency.
- **ServerApp.Economy** is the integration adapter. It consumes the Economy scenario and projects its ledger events into versioned messages for registered institution participants.
- The integration does not recreate or mutate ledger balances. The Economy scenario is executed once; ServerApp transports projections of its event receipts.

The CI workflow checks out Economy at explicit development source revision `870b0d0661d0f6b939e44348bfe428c14852a492`. The pin was advanced deliberately to consume the provenance-aware collectible market API; the project reference now targets Economy's current root .NET 10 project.

## Participants and routing

The initial closed scenario emits seven deterministic ledger events. Each event is delivered to one role projection:

| Economy event | ServerApp participant |
|---|---|
| CurrencyIssued | treasury |
| BusinessCapitalized | employer |
| HouseholdEndowed | household |
| WageAcceptedForClearing | bank-clearing |
| WageSettled | household |
| BankFeePosted | bank-reserves |
| PurchaseSettled | merchant |

The message ID is the Economy operation ID. The envelope uses run ID `market-economy-reference-v1`, message type `economy.ledger-event`, schema version 1, and monotonically increasing virtual delivery steps. Payloads carry the event kind, amount/currency identity, timestamp, ledger operation kind, and signed posting projections derived from the receipt's source/destination account IDs. Issuance is represented as a one-sided positive posting; transfers are represented as balanced negative/positive postings.

Each participant validates the schema and operation/message identity before recording the received projection. The result includes the original Economy scenario result, immutable participant snapshots, and the fabric trace.

## Running the proof

The adapter is exposed as:

```csharp
var result = await HostedMarketEconomySimulation.RunAsync();
```

The ServerApp contract-check executable verifies:
- all seven Economy events are accepted and delivered exactly once in this run;
- every event reaches its intended institution participant;
- the received operation IDs match the Economy ledger receipts;
- payloads retain currency identity and signed posting details;
- independent runs produce the same balances, participant histories, and delivery trace.


## Bunnies collectible → market host adapter

`HostedVisitorCollectibleMarket` adapts the Bunnies conversion event to Economy without making ServerApp the owner of rabbit behavior or economic state.

The input `HostAuthorizedVisitorCollectibleAward` is a host projection of Bunnies' `RabbitFootCollectible` plus the seller entity/account resolved by the trusted host. It preserves:
- `CollectibleId` as the stable award-event ID;
- `WorldId`, rabbit ID, world revision, and simulation tick;
- the Bunnies activity ID and immutable Bunnies source commit SHA;
- the host-resolved Economy seller entity and registered account.

It deliberately omits `OwnerVisitorId`. The host must resolve the authorized session to an Economy seller before constructing this projection. The adapter's `hostAuthorized` argument represents the host's prior authorization decision; it is not authentication and must not be sourced from the browser-local visitor passport.

Registration creates one deterministic Economy item identity and one fixed simulated-currency listing. An exact registration retry is harmless; changed source/seller/price data under the same collectible ID is rejected. Sale requires a separate `custodyConfirmed` decision from the host, so an economic transfer cannot occur merely because a rabbit conversion was proposed. Successful settlement uses the marketplace reserve as buyer and the visitor as seller, then returns Economy's provenance-bearing purchase and ledger receipts.

The adapter remains process-local. It does not persist inventory, account ownership, or market state across restarts; it is not a distributed host service or durable wallet. The host still owns physical pickup, inventory custody, session authorization, and persistence strategy.

The contract checks exercise unauthorized registration, custody rejection, source-provenance preservation, canonical ledger settlement, and exact idempotent replay using the Bunnies source snapshot `f3d9d0f3baacf0b3771476627bc9d69ab276a846`.

## Explicit limits

This is an in-process event-distribution proof, not an interactive bank simulation. The underlying market scenario remains a small, closed fictional ledger flow. It does not model commercial-bank balance sheets, deposit creation, lending, interest, securities, order books, price discovery, external settlement, or real-world custody. The fabric remains process-local, volatile, sequential, and single-host; there is no durable broker, retry, cross-process delivery, or exactly-once guarantee.

No real money, external market data, payment integration, public endpoint, or physical actuation is involved. No package publication or deployment is part of this proof.

## Source and tracking

- [Integration source](../src/ServerApp.Economy/HostedMarketEconomySimulation.cs)
- [Economy market scenario](https://github.com/TrentBest/TheSingularityWorkshop.Economy/blob/development/src/TheSingularityWorkshop.Economy/MarketEconomyScenario.cs)
- [Simulation message fabric](../src/ServerApp.Core/SimulationMessageFabric.cs)
- [ServerApp issue #18](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/18)
- [Economy issue #30](https://github.com/TrentBest/TheSingularityWorkshop.Economy/issues/30)

---

<!-- THE SINGULARITY WORKSHOP FOOTER -->
<p align="center"><img src="https://raw.githubusercontent.com/TrentBest/FSM_API/master/Documentation/Branding/TheSingularityWorkshop.png" alt="The Singularity Workshop" width="200" /></p>
