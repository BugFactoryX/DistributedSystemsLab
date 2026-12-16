# ADR 0002 — Docker Compose orchestration

**Decision status** — Accepted design.

**Implementation status** — The local infrastructure and core service profile run in the canonical Compose graph.

## Context

A learner needs reproducible local infrastructure with an economical default profile. Integration and failure tests also need isolated disposable runs and visible startup dependencies.

## Decision

Use one canonical Docker Compose graph. The core stack contains only the runtime dependencies for checkout. Telemetry and fault tooling use opt-in profiles. Health checks and completion dependencies sequence database readiness, migrations, seeds, and host startup. Use private networks for databases and broker administration, and loopback host bindings for the Gateway, interactive identity endpoint, and enabled telemetry UI. Maintain named development volumes and run-scoped disposable resources for tests. [Infrastructure configuration rules](../engineering-guidelines.md#infrastructure-and-failure-simulation) · [Compose startup ordering](https://docs.docker.com/compose/how-tos/startup-order/)

## Alternatives considered

- .NET Aspire could expose .NET-native orchestration and developer diagnostics. Maintaining a second local definition would add synchronization and qualification work.
- Kubernetes and Helm can support a later deployment lesson about cluster behavior and operating cost.

## Consequences

The same intended graph supports developer startup and process-level verification. The local environment needs a qualified Docker runtime with Linux containers. Bootstrap and reset must account for volume ownership, shared infrastructure failures, and machine resource limits.

## Verification

In ETAP 2, inspect the effective Compose configuration and exercise clean start, health, repeated bootstrap, port exposure and scoped reset. Measure resources before publishing the local requirements. Qualify Windows through WSL 2 and Linux as defined in the [check map](../../.github/GITHUB_GUIDE.md#planned-checks).
