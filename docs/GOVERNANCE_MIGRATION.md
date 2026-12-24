# Governance migration

DistributedSystemsLab adopts the active governance at [DesignPatterns commit `453f3fe3e9592ef85992271b3ae3cade6e3dd200`](https://github.com/BugFactoryX/DesignPatterns/tree/453f3fe3e9592ef85992271b3ae3cade6e3dd200). ETAP 1 compared that committed reference and its scoped instructions with the target foundation. The reference's earlier IACore migration is useful provenance. The rule inventory here uses the 94 numbered rules defined in the DesignPatterns engineering guide at the recorded commit. [Original engineering guidelines](https://github.com/BugFactoryX/DesignPatterns/blob/453f3fe3e9592ef85992271b3ae3cade6e3dd200/docs/engineering-guidelines.md)

The [root AGENTS.md](../AGENTS.md) owns precedence, permissions, routing, and pause conditions. The [engineering guidelines](engineering-guidelines.md) are the canonical detailed rules. Historical decisions and mappings live here. See [Third-party notices](../THIRD-PARTY-NOTICES.md) for the source notice.

## Adopted unchanged

The following 81 rules retain the reference wording. Numeric ranges include all defined IDs between the endpoints.

| Reference IDs | Retained purpose |
| --- | --- |
| `GOV-002–009` | Existing deviations, incremental governance, tooling approval, compliance, risk modes, blocked actions, and canonical ownership. |
| `METHOD-001–010`, `USING-001–002`, `USING-004–005`, `NULL-001–003` | Readable C#, explicit resource and validation effects, project-owned imports, and meaningful missing values. |
| `COLL-001–007`, `TYPE-001–004`, `TYPE-006–009` | Typed models and collections, named decisions and values, explicit wire representations, and review checks. |
| `ASYNC-001–006` | Native async APIs, cancellation, bounded finalization, timeout ownership, failure attribution, and observed resource lifetimes. |
| `ARCH-004`, `DTO-002–003`, `MAP-001–003` | Focused entry points, typed responses, scope of DTOs, and explicit boundary conversion. |
| `CONFIG-001`, `CONFIG-003–011` | Exact-path approval, ownership and consolidation, safe syntax, typed Options, and startup validation. |
| `SEC-001–002`, `SEC-004–007` | Credentials, redaction, data boundaries, input validation, and authorization. |
| `STRUCT-001–008`, `REF-001–003`, `REF-005–006` | Feature-based structure, migrations and moves, dependency and namespace integrity, packaging, and documentation references. |

The root keeps the reference precedence, HARD rules and `STOP_REQUIRED` triggers. It routes the six target scopes and explicitly records GitHub configuration and the read-only reference boundary. **LIGHT**, **STANDARD**, and **STRICT** retain their meaning. The ETAP closure section applies independent review and developer approval to every implementation ETAP. [.NET build defaults](../Directory.Build.props), [editor settings](../.editorconfig), and the [Claude import](../CLAUDE.md) retain their reference content.

## Adapted rules

Each of the 13 adapted rules keeps its original ID and purpose.

| Reference ID | Adaptation and reason |
| --- | --- |
| `GOV-001` | Service and infrastructure work starts with relevant security, telemetry, and tests because those properties constrain the first runtime paths. |
| `USING-003` | Use the target namespace family in the import groups and retain the reference ordering. |
| `TYPE-005` | Keep typed errors and user-facing messages distinct at both terminal and network boundaries. |
| `ARCH-001` | Replace the two-project dependency direction with independent hosts, protected domain/data boundaries, and contract-only service dependencies. Keep Spectre.Console in the presentation boundary. |
| `ARCH-002` | Move business decisions to the service owner. Keep the explicit registry and thin interactive/CLI routes shared by runnable scenarios. |
| `ARCH-003` | Keep justified boundaries and use concrete scenarios to assess the need for a role or abstraction. |
| `ARCH-005` | Keep one implementation in the owning component. Admit shared technical code with actual consumers and keep business logic in its owner. |
| `DTO-001` | Apply boundary models to service and transport interactions while preserving natural types within a feature. |
| `CONFIG-002` | Split SDK, build defaults, central version pins, and consuming project ownership along their actual responsibilities. Several deployable hosts benefit from a single package version owner. |
| `REF-004` | Replace pattern registration with explicit scenario registration alongside host composition. |
| `TEST-001` | Preserve deterministic unit fixtures and exercise real infrastructure at integration and end-to-end levels. Carry over local fixture readability rules. |
| `TEST-002` | Extend evidence attribution to service startup, message routing, state transitions, and recovery. |
| `TEST-003` | Require the actual public, internal, or executable entry point for the relevant claim. Preserve build and publish evidence for guides. |

The surrounding planning and verification text now points to the target project structure, the staged CI check map, and the scenario template. It retains the reference's requirements for affected-path review, exact resource paths, and reporting checks that actually ran.

## New distributed systems rules

| New IDs | Responsibility |
| --- | --- |
| [`DIST-001–002`](engineering-guidelines.md#service-boundaries-and-data-ownership) | Deployable service boundaries, exclusive data ownership, and local invariants. |
| [`DIST-003–004`](engineering-guidelines.md#api-and-message-contracts) | Contract owners, wire versions, compatibility, and retirement. |
| [`DIST-005–009`](engineering-guidelines.md#distributed-state-and-messaging) | Local commits, eventual consistency, sagas, Outbox, Inbox, idempotency, delivery evidence, ordering, and dead letters. |
| [`DIST-010–012`](engineering-guidelines.md#resilience-and-operation-lifetimes) | Retry ownership, deadlines, cancellation, circuit breaking, isolation, and backpressure. |
| [`DIST-013–014`](engineering-guidelines.md#service-security-and-observability) | Identity, authorization, secrets, tracing, logging, metrics, and early verification. |
| [`DIST-015–016`](engineering-guidelines.md#infrastructure-and-failure-simulation) | Compose configuration, local environment ownership, readiness, and controlled failure simulation. |
| [`DIST-017`](engineering-guidelines.md#integration-and-end-to-end-evidence) | Real dependency and separate service process evidence. |

The lab added TEST-004 after the migration. The check status vocabulary and independent ETAP closure are additional workflow requirements. Their owning sections are in [Verification and review](engineering-guidelines.md#verification-and-review) and [Implementation ETAP closure](engineering-guidelines.md#implementation-etap-closure).

## Reference-specific rules and material

| Reference scope | Disposition and rationale |
| --- | --- |
| Console-wide offline restriction and exclusion of DBs, web hosts, containers, and external services | Applies to the DesignPatterns console project. Target unit fixtures keep local determinism. The lab runtime and its integration checks require real service boundaries and local dependencies. |
| GoF categories, `IPatternExample` registration, and display-name-to-folder conventions | Belong to the DesignPatterns catalog. Use stable scenario IDs and explicit guide paths in the target registry. Retain shared dispatch, fresh scenario execution, and packaging verification. |
| Tests mirroring GoF folders and headings used to parse literal expected console output | Reference fixtures. Target test ownership follows service, contract, scenario, and public entry point. Evidence depends on the scenario's actual observable result. |
| Reference solution names, project-local package pins, lesson assets, historical IACore findings, and old CI results | Target-specific artefacts or historical evidence. The target uses its own paths, dependencies, and observed checks. |

Every numbered rule in the active reference guide has a retained or adapted target rule. Reference-only unnumbered restrictions are identified above. The target's six scoped `AGENTS.md` files route work to the single canonical engineering guide.
