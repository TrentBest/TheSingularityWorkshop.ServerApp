<!-- The Singularity Workshop moniker -->

# ServerApp — Agent Onboarding

This file is the repository-specific admission and orientation contract for automated contributors. It supplements, and does not replace, [AGENTS.md](AGENTS.md). If instructions conflict, follow the stricter safety boundary and stop to report the conflict.

## Mission and ownership

ServerApp owns host-side provisioning, policy, persistence, operational role lifecycle, bounded routing, and the governance of approved server roles and remote-compute sessions. It coordinates, but does not replace:

- **FSM_COS** for MicroBundle resolution, dependency composition, bounded arbitration, and RuntimeAssembly creation.
- **FSM_Execution** for governed workflow/task lifecycle.
- **FSM_API** for state/context and process-group execution primitives.
- **Profiles** for external identity/profile mapping.
- **CiAi** for workflow evidence production and autonomous-development orchestration.

Read [AGENTS.md](AGENTS.md), the [Domain Charter](docs/SERVERAPP_DOMAIN_CHARTER.md), [Architecture](docs/ARCHITECTURE.md), and [Documentation Index](DOCUMENTATION_INDEX.md) before changing domain or host boundaries.

## Admission is not authority

Presence of this document is a prerequisite for considering ServerApp as an automated-development target. It does **not** itself certify the repository, authorize autonomous dispatch, grant credentials, or permit execution of an approved action.

Before a task is admitted, the coordinator must independently verify the current repository identity, this file and the governing onboarding policy, the exact candidate commit/ref, the requested task scope, required checks, and the applicable trust/evidence policy. Missing, stale, contradictory, or unverifiable evidence means **NOT ELIGIBLE** and must fail closed.

## Branch and release governance

- The permanent branch model is exactly `development` (active source) and `master` (published/stable snapshot).
- Work only on the existing `development` branch. Never create a branch, tag, release branch, or handoff branch.
- Never delete, rewrite, force-update, or otherwise reconcile branches. Extra refs are preserved for owner-led reconciliation; report Sith Policy as non-compliant rather than attempting cleanup.
- Do not modify `master`, merge a pull request, publish a package, create a release, deploy, or alter production infrastructure without explicit owner authorization for that specific action.
- Keep NuGet frozen. Do not change package publication state or dependency pins merely to make an integration appear complete.

## Implementation rules

1. Inspect the current `development` and `master` heads, relevant CI runs, working tree/source history, and all directly affected contracts before writing.
2. Use .NET 10 and the repository's established stack. Prefer FSM_API for applicable state ownership. Do not introduce competing lifecycle/state authorities or unnecessary dependencies.
3. Preserve existing work. Make the smallest coherent change; align implementation, deterministic contract tests, documentation, and workflow evidence.
4. Bind claims to exact commits and exact-head CI. A green run on a parent or another branch is not proof for the current candidate.
5. Treat provider claims as untrusted until independently verified. Preserve exact repository, workflow, event/ref, run/attempt, artifact identity, immutable workflow revision, digest, and required-check bindings wherever the contract requires them.
6. Keep human review, decision, and apply as distinct authenticated operations. Revalidate trust at apply time. A producer notice, test report, or approval record alone does not authorize an FSM_Execution transition.
7. Do not invent issuer/audience/client credentials, provider credential sources, observer profiles, artifact names/schemas, durable paths, or task bootstrap semantics. Require explicit host-owned configuration and fail closed when required values are absent.
8. Keep HTTP binding loopback-only unless the owner explicitly approves a separately specified HTTPS ingress. Never expose public endpoints or enable live provider dispatch/model invocation by implication.
9. Do not commit secrets, tokens, local environment files, production connection strings, or generated diagnostic clutter.

## Evidence and reporting

For each change, record:

- exact starting and resulting `development` commit SHAs and parent relationship;
- files and contracts changed;
- deterministic tests added or updated;
- exact-head CI run URL, conclusion, and relevant job/check names;
- remaining limitations and any owner decision required.

Use the terms **implemented**, **source-inspected**, **contract-tested**, **CI-verified**, **deployed**, and **production-proven** precisely. Do not conflate them.

## Current ADP host-integration boundary

The executable host's current capabilities and limitations are tracked in [CiAi Host Integration](docs/CIAI_HOST_INTEGRATION.md) and issue [#25](https://github.com/TrentBest/TheSingularityWorkshop.ServerApp/issues/25). In particular, do not infer that source-level observer, evidence-staging, approval, or Execution components are active merely because their projects or tests exist. Host registration, exact producer artifact contract, durable task bootstrap, authenticated human routes, and end-to-end lifecycle proof must each be independently demonstrated before claiming operational ADP integration.

## Stop conditions

Stop without making the consequential change when a task requires branch cleanup, master mutation, merge/release/deployment, credential creation or access, public ingress, live provider/model invocation, task transition, an unresolved product decision, or a dependency/API mismatch. Report the precise blocker and the evidence needed to resume.
