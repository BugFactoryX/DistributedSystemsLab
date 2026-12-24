# Architecture

## Status

The accepted architecture runs locally in the [core service profile](GETTING_STARTED.md#start-the-core-services). It builds the Gateway and three ASP.NET Core service hosts, applies each owner's PostgreSQL migrations, and starts Keycloak and RabbitMQ. See the [roadmap](ROADMAP.md) for validation evidence and later ETAPs.

## System context

A learner places a synthetic order, follows the resulting messages and state changes, and verifies how the flow recovers from a controlled local failure.

```mermaid
flowchart LR
    Learner["Learner or test runner"] -->|"HTTPS REST"| Gateway["YARP Gateway"]
    Learner -->|"OIDC over HTTPS"| Identity["Keycloak"]
    Gateway -.->|"OIDC discovery"| Identity
    Orders -.->|"Service token"| Identity
    Gateway -->|"Private HTTPS"| Orders["Orders"]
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

Compose builds the optimized Keycloak image and the patched RabbitMQ image for each project. The broker keeps its existing node name, bindings and volume. The PostgreSQL bootstrap and service migrations use the retained databases when the same project starts again. [Image versions and scan evidence](IMAGE_AUDIT.md)

User flows use OIDC and machine calls use service identities. The hosts instrument HTTP, broker delivery and saga work with OpenTelemetry and structured process logs. The collector, Prometheus, Grafana and Tempo are planned for ETAP 9. [Compose decision](adr/0002-docker-compose-orchestration.md) · [Identity decision](adr/0006-identity-and-security.md) · [Telemetry decision](adr/0007-opentelemetry-observability.md)

## Repository structure

[The solution](../DistributedSystemsLab.slnx) contains the Gateway, three separately deployable business hosts, two technical libraries and three test projects. The [source tree](../src/README.md) and [test guide](../tests/README.md) document project ownership. The [Compose file](../infra/compose.yaml) defines the running topology, and the [contract scope](../contracts/AGENTS.md) identifies change owners for the published interfaces.

[Engineering dependency rules](engineering-guidelines.md#architecture-and-dependency-boundaries) · [Repository workflows](../.github/GITHUB_GUIDE.md)
