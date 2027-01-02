# CiAi notice-verification binary record format

**Status:** implemented codec; the durable verification journal still uses its existing JSONL store. This document describes the binary representation contract and the boundary tested in CI. It does not claim that the JSONL journal has been migrated.

## Ownership

- TheSingularityWorkshop.FSM_Serialization supplies IBinaryStream, MemoryBinaryStream, and BinaryStreamExtensions.ReadExactly.
- ServerApp owns the meaning and versioned field layout of a notice-verification record.
- The journal continues to own append ordering, durable flush, replay, and legal state transitions.
- This codec does not provide cross-process locking, atomic file replacement, cryptographic authenticity, or approval/task mutation.

The CI workflow checks out FSM_Serialization at immutable commit
b3e37f811cd3edb817913fdca1aa9ea10542b3aa and builds it as source. This avoids an unpinned package restore or a NuGet publication.

## Version 1 layout

All integer fields are little-endian. Strings are strict UTF-8 with a 16-bit unsigned byte length prefix. 0xFFFF denotes null only for nullable fields.

| Field | Encoding | Bound |
|---|---|---:|
| Magic | ASCII SVCV | 4 bytes |
| Format version | unsigned byte, value 1 | 1 byte |
| Verification state | unsigned byte, defined enum value | 1 byte |
| Attempt count | signed 32-bit integer | non-negative |
| Created timestamp | signed 64-bit UTC ticks | valid DateTimeOffset range |
| Updated timestamp | signed 64-bit UTC ticks | not before creation |
| Receipt ID | length-prefixed UTF-8 | 1–256 bytes |
| Payload SHA-256 | length-prefixed lowercase ASCII hex | exactly 64 bytes |
| Admission ID | nullable length-prefixed UTF-8 | 1–256 bytes when present |
| Last failure | nullable length-prefixed UTF-8 | 1–1000 bytes when present |

The complete record is bounded to 4096 bytes. The decoder rejects empty/oversized records, unknown versions and states, malformed UTF-8, invalid field lengths, impossible timestamps, invalid state/identity combinations, truncation, and trailing bytes. The encoder validates the semantic record before writing.

## Evidence

ServerAppCiAiNoticeVerificationRecordBinaryCodecContractChecks exercises deterministic output, round-trip semantics, every truncated prefix, unknown version, trailing bytes, oversized input, and invalid enum values. The codec is not yet the journal's persistence backend; that migration is a separate step requiring compatibility/recovery tests and an explicit file-format cutover plan.

## Next gate

Before replacing JSONL storage, add golden version-1 byte fixtures, restart/replay tests, interrupted-write recovery behavior, and an explicit policy for existing JSONL files. Do not silently reinterpret or overwrite existing journal data.
