# Implementation roadmap

ETAP 0 approved the architecture and delivery sequence. This roadmap records the evidence for each ETAP. Developer approval follows the [ETAP closure process](engineering-guidelines.md#implementation-etap-closure).

**Implemented** means the documented capability exists in the checkout. **Validated locally** means the listed evidence was observed in a qualifying local run. **Planned** describes future work. **Blocked** names a missing release prerequisite.

## Implementation ETAPs

| ETAP | Scope | Target acceptance evidence | Status |
| --- | --- | --- | --- |
| 1 — Governance & Repository Foundation | Rules, source migration, scoped instructions, repository defaults, ADRs, and CI plan. | Reference fidelity, scoped routing, link and syntax checks, complete diff, and independent review. | Implemented |
| 2 — Infrastructure Foundation | Local Compose, PostgreSQL bootstrap, RabbitMQ, Keycloak, readiness, security and telemetry defaults, and infrastructure fixtures. | Repeatable start and reset, effective configuration and resource limits, [database ownership, role isolation, and fixture migration integration tests](adr/0003-database-per-service.md#etap-2-infrastructure-fixtures), port isolation, and [synthetic secret isolation and secret/token redaction](adr/0006-identity-and-security.md#etap-2-secret-isolation). | Validated locally |
| 3 — Core Services | Orders, Inventory, Payments, their actual service databases and EF Core migrations, scoped database credentials, initial telemetry, and service-owned invariants. | [Migration integration tests and schema checks for each service](adr/0003-database-per-service.md#etap-3-service-migrations), real storage tests for concurrent stock, and [service and database tests](ARCHITECTURE.md#order-acceptance-and-idempotency) proving the original order receipt on equivalent replay, the service-level conflict for different content, and exactly one order and one initial Outbox command on concurrent equivalent requests. | Validated locally |
| 4 — Service Communication | YARP, REST, gRPC, service identity, and request time budget. | Verified the Orders HTTP receipts and replays, authorization, deadlines, live contracts, and [bearer transport and authorization](adr/0006-identity-and-security.md#etap-4-bearer-transport-and-authorization). The independent STRICT review approved isolated lab use. | Validated locally |
| 5 — Distributed Messaging | Broker routing, Outbox, Inbox, confirms, acknowledgements, retry, and dead letters. | Windows/WSL 2 passed all 62 Release tests, including delivery ambiguity, relay concurrency, and RabbitMQ and PostgreSQL recovery. Linux passed locked restore, Release build, formatting and all 21 unit, contract and architecture tests. The independent STRICT review approved isolated lab use. | Validated locally |
| 6 — Distributed Transactions & Consistency | Durable saga, compensation, and reconciliation. | Windows/WSL 2 passed all 79 Release tests, including 55 integration and end-to-end cases. Linux passed locked restore, Release build, formatting and all 24 unit, contract and architecture tests. The [saga verification](adr/0005-saga-orchestration.md#verification) covers durable closure, retained-data upgrade, reconciliation and late delivery after restart. The independent STRICT review approved isolated lab use. | Validated locally |
| 7 — Resilience & Fault Tolerance | Retry budgets, circuit breaker, rate limit, isolation, overload behavior, and shutdown. | Measurable bounded failure and recovery under controlled load. | Planned |
| 8 — Security | Minimize and verify privileges, extend transport qualification, and exercise advanced key rotation and mTLS. | Service and user authorization regressions, key rotation and mTLS evidence, and retained trust-boundary evidence. | Planned |
| 9 — Observability | OTel Collector, Prometheus, Grafana, Tempo, and dependency views. | Correlated successful and compensated workflows with safe logs, metrics, and trace evidence. | Planned |
| 10 — Failure Simulation & Recovery | Disposable fault profile, bounded activation, cleanup, and failure catalog. | Fault activation and scenario-specific recovery assertions, including after interrupted runs. | Planned |
| 11 — Interactive Demonstration Console | Spectre.Console, scriptable CLI, scenario status, and packaged guides. | Verify menu and CLI dispatch, redirected output, exit codes, and packaged guide lookup. Assert each selected scenario's business outcome and failure isolation. | Planned |
| 12 — Integration & Qualification Testing | Full recovery, integration, contract, security, and performance qualification, including Linux and Windows–WSL 2. | Reproducible reports for the declared platform and resource matrix. | Planned |
| 13 — Documentation & GitHub Publication | Final English guides, diagrams, publication checks, licenses and release artifacts. | A fresh checkout follows the quickstart and the active GitHub gates and publish content are independently verified. | Planned |

## Publication readiness

| Prerequisite | Status |
| --- | --- |
| Container advisories | **Blocked.** PostgreSQL has two critical and 114 high matches. Keycloak retains one high scanner match after the CA update. RabbitMQ and all four application hosts cleared the high and critical scan. [Image audit](IMAGE_AUDIT.md) |
| Project license | **Blocked.** The proposed project-wide MIT grant requires copyright holder confirmation. The derived material has its own documented attribution. [Third-party notices](../THIRD-PARTY-NOTICES.md) |
| Hosted checks and review | Require evidence for the candidate commit and approval under the repository workflow. [GitHub guide](../.github/GITHUB_GUIDE.md#workflow-and-branch-governance) |

The [CI checks](../.github/GITHUB_GUIDE.md#checks-in-the-workflow) describe the active workflow definition. The [scenario index](SCENARIO_INDEX.md) connects runnable exercises to their test evidence.
