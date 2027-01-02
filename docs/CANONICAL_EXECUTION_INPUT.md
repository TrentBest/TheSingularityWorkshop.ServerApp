# Canonical execution input contract

`CanonicalExecutionInput` is the bounded, versioned input record intended to be the common deterministic input to independent ServerApp workers.

## Record identity

Each record carries:

- a non-empty input ID;
- run and scheduler identities;
- schema version 1;
- a one-based sequence number and a non-negative virtual tick;
- a deterministic integer seed;
- a state identity; and
- a UTF-8 payload bounded to 64 KiB.

The SHA-256 digest is computed over every field in a fixed binary order. Strings are encoded by `BinaryWriter` with their length prefix, so field boundaries are unambiguous. The digest is a content fingerprint, not an authentication signature.

## Ordered stream rules

`CanonicalExecutionInputStream` is scoped to one run and scheduler. It accepts sequence numbers contiguously from one, rejects tick regression, and rejects reuse of a sequence by a different input. An exact retry of an already accepted input ID returns `Duplicate`; reusing that ID with any changed field is rejected.

A duplicate retry is checked before the next-sequence rule, allowing a caller to safely retry an earlier accepted record without advancing the stream. A new record must be the next sequence. Acceptance and stream counters are synchronized for concurrent callers within this process, so simultaneous identical retries produce one acceptance and duplicate dispositions for the rest.

## Boundary

The validator retains each accepted input ID and digest for the lifetime of the stream instance so it can recognize retries; memory use therefore grows with the number of accepted records. Hosts must scope and retire stream instances deliberately rather than treating this in-memory history as durable storage.

This implementation is an in-memory, single-process contract validator. It does not persist records, transmit them between processes, establish worker identity, supervise worker processes, suppress a shadow worker's output, or fence a stale primary. Those are separate host capabilities and must be proven independently before ServerApp claims redundant multi-process execution.