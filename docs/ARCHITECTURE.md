# Architecture

## Status

The decisions in this document were approved as the ETAP 0 design. PostgreSQL, RabbitMQ, and Keycloak run in the [local infrastructure](GETTING_STARTED.md#start-the-local-infrastructure). The [core service profile](GETTING_STARTED.md#start-the-core-services) builds three service hosts and applies their own PostgreSQL migrations. The distributed workflow and its scenarios follow the [implementation roadmap](ROADMAP.md).

## System context

A learner places a synthetic order, follows the resulting messages and state changes, and verifies how the flow recovers from a controlled local failure.

```mermaid
flowchart LR
    Learner["Learner or test runner"] --> Console["Demonstration console / CLI"]
    Learner --> Gateway["YARP Gateway"]
    Console --> Gateway
    Console --> Identity["Keycloak"]
    Gateway --> Orders["Orders"]
    Orders -->|"gRPC availability"| Inventory["Inventory"]
    Orders <-->|"commands and outcomes"| Rabbit["RabbitMQ"]
    Inventory <--> Rabbit
    Payments["Payments simulator"] <--> Rabbit
    Orders --> OrdersDb[("Orders database")]
    Inventory --> InventoryDb[("Inventory database")]
    Payments --> PaymentsDb[("Payments database")]
    Identity --> IdentityDb[("Identity database")]
```

## Service boundaries

| Component | Owned behavior and state |
| --- | --- |
| Orders | Local product offers, price snapshots, order state, client idempotency, and the durable checkout saga. |
| Inventory | Available stock, multi-item reservations, allocation, release, and concurrent stock invariants. |
| Payments | Synthetic authorization, refusal, and reversal, with a durable record keyed by operation identity. Payment exercises use synthetic amounts and outcomes. |
| YARP Gateway | Public HTTP routing, TLS entry, route authorization, and admission controls. Business authorization remains with the owning service. |
| Keycloak | Local identities, client registrations, and token issuance. It has its own database and credentials. |
| Console and CLI | Scenario catalog, execution, health and state views, and packaged guides. It uses documented service contracts and a local fault runner. |

Each business service owns its deployable host and database. Commands to the three business services cross versioned interfaces. The topology reserves future Catalog, Shipping, or Notification contexts for separately justified learning outcomes. [Service decision](adr/0001-service-boundaries.md) · [Database decision](adr/0003-database-per-service.md)

## Communication and order flow

The public entry point is REST through YARP. Orders queries availability through Inventory's versioned gRPC API with a bounded deadline. RabbitMQ transports asynchronous workflow commands and outcomes.

### Order acceptance and idempotency

`POST /api/v1/orders` returns `202 Accepted` with the order ID and its `Location` after a successful local commit. Orders scopes `Idempotency-Key` to the authenticated caller identity and the order-acceptance operation. It stores a deterministic fingerprint of canonical, validated request data. Equivalent requests use the same fingerprint regardless of JSON property order.

For the same caller, operation, and key, an equivalent request returns the original acceptance receipt and order reference. Reusing the key with a different fingerprint returns `409 Conflict`. A database unique constraint on the caller, operation, and key protects concurrent submissions. Orders commits the idempotency record, the order, the saga, and exactly one initial Outbox command in the same PostgreSQL transaction. A competing request uses the committed winner's fingerprint and receipt to decide whether to return the original order or a conflict. The versioned order API reports subsequent progress independently of the acceptance receipt. [Idempotency rule](engineering-guidelines.md#distributed-state-and-messaging)

The order owner can request cancellation with `POST /api/v1/orders/{orderId}/cancel` and the `orders.write` scope. A `202 Accepted` response points to the order resource while compensation proceeds. Repeating an accepted cancellation returns the same URI. A confirmed order returns `409 Conflict`. The detail and event endpoints expose persisted progress to the order owner.

The following sequence shows successful checkout and a definitive payment refusal.

```mermaid
sequenceDiagram
    participant C as Client
    participant O as Orders and saga
    participant R as RabbitMQ
    participant I as Inventory
    participant P as Payments
    C->>O: Place order with idempotency key
    O-->>C: 202 Accepted, order ID and Location
    O->>R: ReserveStock
    R->>I: ReserveStock
    I->>R: StockReserved
    R->>O: StockReserved
    O->>R: AuthorizePayment
    R->>P: AuthorizePayment
    alt Authorized
        P->>R: PaymentAuthorized
        R->>O: PaymentAuthorized
        O->>R: CommitStock
        R->>I: CommitStock
        I->>R: StockCommitted
        R->>O: StockCommitted
        O->>O: Confirm the order
    else Declined
        P->>R: PaymentDeclined
        R->>O: PaymentDeclined
        O->>R: CloseStock and ClosePayment
        R->>I: CloseStock
        I->>R: StockClosed
        R->>P: ClosePayment
        P->>R: PaymentClosed
        R->>O: StockClosed and PaymentClosed
        O->>O: Cancel the order
    end
```

An ambiguous result stays recoverable through a stable operation ID and owner-side reconciliation. Orders enters `Cancelled` only after durable closure at every relevant owner, including a closure record for an unseen operation, and verified compensation for any applied effect. Outbox and Inbox keep local state transitions atomic with message records. At-least-once delivery assumes available durable storage, applicable broker guarantees, and bounded retention. Business idempotency is established at each owner. [RabbitMQ decision](adr/0004-rabbitmq-messaging.md) · [Saga cancellation protocol](adr/0005-saga-orchestration.md#cancellation-and-late-delivery) · [Contract decision](adr/0008-contract-versioning.md)

## Local deployment and telemetry

The core Compose profile runs the Gateway and three business hosts with Keycloak, RabbitMQ, and PostgreSQL. Logical service databases and credentials share one local PostgreSQL instance and its failure domain. The Gateway and Keycloak bind to loopback. Orders REST and Inventory gRPC listen on private TLS endpoints. Service health endpoints stay inside the lab. Optional telemetry and fault profiles follow in later stages.

Use OIDC for users, explicit service identities for machine calls, and OpenTelemetry for correlated signals. The initial paths include scoped authorization, health and trace context, and tests. The full optional profile adds Prometheus, Grafana and Tempo. [Compose decision](adr/0002-docker-compose-orchestration.md) · [Identity decision](adr/0006-identity-and-security.md) · [Telemetry decision](adr/0007-opentelemetry-observability.md)

## Repository structure

| Path | ETAP 1 content |
| --- | --- |
| Repository root | Governance, onboarding, security reporting, source attribution, and editor, Git, Docker ignore, SDK, and MSBuild defaults. |
| [`.github/`](../.github/GITHUB_GUIDE.md) | Agent adapter, review template, and planned checks. |
| [`docs/`](README.md) | Architecture, ADRs, learning material, governance, and development roadmap. |
| [`src/`](../src/README.md) and [`tests/`](../tests/README.md) | Ownership guidance and scoped instructions. |
| [`contracts/`](../contracts/AGENTS.md), [`infra/`](../infra/AGENTS.md), and [`docs/scenarios/`](scenarios/AGENTS.md) | Scoped instructions. |

The approved runtime layout uses one solution and one project per deployable host. These entries are planned.

```text
DistributedSystemsLab.slnx
.github/workflows/
contracts/openapi/ · contracts/grpc/ · contracts/messaging/
infra/compose.yaml · infra/docker/ · infra/observability/
src/DistributedSystemsLab.Gateway/ · src/DistributedSystemsLab.Console/
src/Services/DistributedSystemsLab.Orders/
src/Services/DistributedSystemsLab.Inventory/
src/Services/DistributedSystemsLab.Payments/
tests/DistributedSystemsLab.UnitTests/
tests/DistributedSystemsLab.IntegrationTests/
tests/DistributedSystemsLab.ContractTests/
tests/DistributedSystemsLab.ArchitectureTests/
tests/DistributedSystemsLab.EndToEndTests/
```

The [roadmap](ROADMAP.md) assigns runtime delivery and verification to subsequent ETAPs. The [engineering guidelines](engineering-guidelines.md) define how to verify service boundaries, compatibility, and data ownership as the projects are introduced.
