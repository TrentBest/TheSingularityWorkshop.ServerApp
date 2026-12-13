# External Identity Binding Store

## Purpose and ownership

`ServerApp.FileStore.FileProfileExternalIdentityBindingStore` is the ServerApp host's durable adapter for the provider-neutral `IProfileExternalIdentityBindingStore` contract in Profiles.

Profiles defines the mapping vocabulary:

- `ExternalIdentityReference` is the exact provider/issuer plus provider-issued subject.
- `ProfileExternalIdentityBinding` maps that reference to a `ProfileId`.
- The issuer and subject together form the external identity key. A subject is not assumed to be an email address.

Profiles does not authenticate a caller, validate a token, authorize account linking, normalize provider values, or retain credentials. Trusted ServerApp host code must authenticate the external principal, canonicalize issuer/subject according to the provider contract, authorize the mapping operation, and only then call this store. The store is not an OIDC integration or an approval system.

## Durable representation

The store owns two files in the configured directory:

- `profile-external-identities.jsonl`: append-only version-1 records.
- `profile-external-identities.lock`: an exclusive file handle used to serialize writers/readers across store instances and, on supported local filesystems, processes.

Each record contains a monotonically increasing sequence, operation (`add` or `remove`), issuer, subject, ProfileId GUID, UTC timestamp, previous-record hash, and record hash. The SHA-256 hash is computed over a canonical representation that includes the previous hash. The first record is anchored to 64 zeroes. Records are UTF-8 JSON followed by a line-feed delimiter; the maximum serialized record size is 16 KiB.

A successful add or removal appends the record and calls `Flush(flushToDisk: true)` before returning. An exclusive lock file serializes the read/replay/append sequence so two store instances cannot both bind the same issuer/subject pair. Lock acquisition retries for a bounded period (200 attempts with 25 ms delays) and then fails with a timeout. Cancellation is observed while waiting for the in-process gate and file lock.

## Recovery and failure behavior

Every operation replays the journal and rebuilds the current mapping set. Replay validates schema version, sequence continuity, operation, identity bounds, ProfileId, previous-hash linkage, and the SHA-256 record hash. Empty, malformed, oversized, out-of-order, unknown-operation, hash-invalid, or unterminated records fail closed with `InvalidDataException`; the store does not silently discard an incomplete tail.

Removal appends a tombstone. It removes the mapping from current lookup results but does not erase the historical add/remove records. A removed external identity can be added again later as a new journal event.

## Security and operational limits

- The journal contains issuer, subject, and ProfileId values in plaintext. Protect its directory with restrictive filesystem ACLs, backups, and host-level access controls.
- The hash chain detects accidental changes and unsophisticated record edits, but it is not a keyed MAC or digital signature. An actor able to rewrite the whole journal can recompute the chain. It does not establish authenticity against a privileged filesystem attacker.
- The current implementation replays the full journal for each operation and has no checkpoint/compaction or retention mechanism. This is a bounded-record, early host adapter—not yet a high-volume identity database.
- The lock and durability contract is intended for a supported local filesystem. CI currently tests competing store instances, not multi-machine or network-filesystem locking semantics.
- A successful mapping lookup is not proof that the caller is authenticated or authorized. The host must make those decisions independently.

## Contract evidence

The ServerApp FileStore contract checks cover:

- persistence and lookup after store reconstruction;
- append-only removal tombstones and restart behavior;
- concurrent inserts through separate store instances, with exactly one winner;
- distinct issuers sharing the same subject value;
- hash-chain tampering rejection; and
- fail-closed behavior for an incomplete final record.

The adapter is one host-owned persistence slice needed by the planned ADP identity boundary. It does not complete authenticated notice ingress, provider-run observation, evidence acceptance, human approval, or autonomous task dispatch.
