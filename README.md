# DistributedSystemsLab

![DistributedSystemsLab banner showing a .NET 10 distributed order-processing workflow](docs/assets/distributed-systems-lab-banner.png)

[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
[![RabbitMQ](https://img.shields.io/badge/RabbitMQ-messaging-FF6600)](https://www.rabbitmq.com/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-persistence-336791)](https://www.postgresql.org/)

DistributedSystemsLab is a hands-on .NET 10 lab for distributed system design. An order crosses three independently deployable ASP.NET Core services and reaches a durable outcome even when messages are duplicated or a response is lost. The lab uses synthetic data and runs locally with Docker Compose.

[Get started](#getting-started) · [See the architecture](#system-architecture) · [Run a scenario](#demonstration-scenarios) · [Read the ADRs](docs/adr/README.md)

## Technology stack

| Area | Technologies |
| --- | --- |
| Application | C# and ASP.NET Core on .NET 10, YARP API Gateway, REST/OpenAPI and gRPC/Protobuf |
| State and messaging | PostgreSQL, EF Core, Npgsql, RabbitMQ quorum queues and CloudEvents envelopes |
| Identity and telemetry | Keycloak OIDC, scoped JWT bearer tokens, local TLS and OpenTelemetry instrumentation |
| Local verification | Docker Compose, xUnit, Microsoft Testing Platform and GitHub Actions workflow definitions |

## Implemented distributed systems patterns

- **Microservices architecture and Database per Service.** Each business service owns its deployable, schema, credentials and migrations. The local lab hosts the separate databases on one PostgreSQL instance.
- **Event-driven architecture.** RabbitMQ routes versioned commands and outcomes. Durable queues, publisher confirms and retry handle interrupted delivery.
- **Saga orchestration and compensation.** Orders tracks each step, retries uncertain outcomes using stable operation IDs and waits for durable closure before cancelling an order.
- **Transactional Outbox and Inbox.** A service persists its outgoing work with local state and handles an incoming message in the same transaction as its business effect.
- **Idempotency and eventual consistency.** The API replays equivalent order submissions. Message and operation identities guard repeated deliveries and late effects.
- **Fault tolerance.** Recovery tests exercise late commands, acknowledgement loss, broker and database interruption, and service restart. Orders bounds the time and concurrent requests for gRPC availability.

## System architecture

```mermaid
flowchart LR
    Client["Client or test runner"] -->|"OIDC tokens"| Identity["Keycloak"]
    Client -->|"HTTPS REST"| Gateway["YARP Gateway"]
    Gateway -->|"HTTPS REST"| Orders["Orders"]
    Orders -->|"HTTPS gRPC availability"| Inventory["Inventory"]
    Orders <-->|"commands and outcomes"| Rabbit["RabbitMQ"]
    Inventory <--> Rabbit
    Payments["Payments"] <--> Rabbit
    Orders --> OrdersDb[("Orders database")]
    Inventory --> InventoryDb[("Inventory database")]
    Payments --> PaymentsDb[("Payments database")]
```

[Service boundaries and local topology](docs/ARCHITECTURE.md#service-boundaries)

## Distributed order workflow

```mermaid
sequenceDiagram
    participant C as Client
    participant G as YARP Gateway
    participant O as Orders saga
    participant R as RabbitMQ
    participant I as Inventory
    participant P as Payments
    C->>G: POST /api/v1/orders + Idempotency-Key
    G->>O: Forward authenticated request
    O->>O: Commit order, receipt, saga and Outbox row
    O-->>G: 202 Accepted and Location
    G-->>C: 202 Accepted and Location
    O->>R: ReserveStock
    R->>I: ReserveStock
    I-->>O: StockReserved via RabbitMQ
    O->>R: AuthorizePayment
    R->>P: AuthorizePayment
    alt Authorized
        P-->>O: PaymentAuthorized via RabbitMQ
        O->>R: CommitStock
        R->>I: CommitStock
        I-->>O: StockCommitted via RabbitMQ
        O->>O: Confirm the order
    else Declined
        P-->>O: PaymentDeclined via RabbitMQ
        O->>R: CloseStock and ClosePayment
        R->>I: CloseStock
        R->>P: ClosePayment
        I-->>O: StockClosed via RabbitMQ
        P-->>O: PaymentClosed via RabbitMQ
        O->>O: Cancel after both owners confirm closure
    end
    C->>G: GET the order at Location
```

[Checkout and reconciliation](docs/adr/0005-saga-orchestration.md#timeouts-and-reconciliation)

## Service responsibilities

| Component | Responsibility |
| --- | --- |
| [Gateway](src/DistributedSystemsLab.Gateway/) | Terminates public TLS, applies route authorization and forwards versioned Orders HTTP requests. |
| [Orders](src/Services/DistributedSystemsLab.Orders/) | Owns offers, order placement, acceptance receipts, status and the durable checkout saga. |
| [Inventory](src/Services/DistributedSystemsLab.Inventory/) | Owns available stock, reservations, allocation, release and the gRPC availability query. |
| [Payments](src/Services/DistributedSystemsLab.Payments/) | Simulates authorization, decline and reversal. It records each operation durably using synthetic data. |

## Communication and messaging

Orders publishes the [OpenAPI v1 contract](contracts/openapi/orders/v1.json). Inventory owns the [Protobuf v1 contract](contracts/grpc/inventory/v1/availability.proto) that Orders uses for synchronous availability. Checkout advances asynchronously using [versioned RabbitMQ commands and events](contracts/messaging/v1/envelope.schema.json). Each producer publishes to its own exchange, and each recipient consumes from its own queue. [Messaging ADR](docs/adr/0004-rabbitmq-messaging.md)

## Data consistency and transactions

A successful local commit returns `202 Accepted`. Read the order and its event history to track the eventual outcome. The Outbox relay uses durable leases and records publisher confirmations. The Inbox commits deduplication and the business effect before acknowledging delivery. Each service also protects its own operations against equivalent retries and late commands. [Transaction and idempotency details](docs/ARCHITECTURE.md#order-acceptance-and-idempotency)

## Security and observability

The local deployment uses trusted TLS for protected HTTP and gRPC paths. Keycloak issues tokens with explicit audiences and scopes, and Orders enforces caller ownership. Private Docker networks and scoped database and broker credentials isolate the services. OpenTelemetry instruments HTTP, messaging and saga processing with correlated context. The [observability ADR](docs/adr/0007-opentelemetry-observability.md) tracks the later collector and dashboard profile. See [SECURITY.md](SECURITY.md) for private reporting.

## Getting started

Install the SDK pinned in [global.json](global.json), PowerShell 7.4+, OpenSSL, Docker Engine 28+ and Docker Compose 2.23.1+. On Windows, use Docker Desktop with the WSL 2 Linux engine. The local image builds use NuGet and Alpine package repositories. Review the [open image findings](docs/IMAGE_AUDIT.md) before publication.

```powershell
./infra/scripts/lab.ps1 -Action Up -CoreServices
./infra/scripts/lab.ps1 -Action Status
```

The Gateway listens at `https://localhost:7443` and Keycloak at `https://localhost:8443`. Use the generated project CA for trusted requests. [Credentials, API access, test setup and cleanup](docs/GETTING_STARTED.md)

## Demonstration scenarios

| Exercise | What to observe |
| --- | --- |
| [Confirmed checkout](docs/SCENARIO_INDEX.md#checkout-happy) | Payment authorization and stock allocation precede confirmation. |
| [Declined payment](docs/SCENARIO_INDEX.md#payment-refusal) | Inventory releases the reservation and the saga waits for closure before cancellation. |
| [Duplicate delivery](docs/SCENARIO_INDEX.md#message-duplication) | Repeated delivery preserves a single committed stock effect. |
| [Delayed outcome](docs/SCENARIO_INDEX.md#delayed-stock-outcome) | Reconciliation reuses the original reservation operation ID before the delayed response arrives. |
| [Availability deadline](docs/SCENARIO_INDEX.md#inventory-availability) | A bounded gRPC request times out and a later request recovers. |

## Testing and quality gates

The solution includes unit, contract, architecture, integration and end-to-end coverage. The integration suite runs against real PostgreSQL, RabbitMQ, Keycloak and the Compose service hosts. The CI definition checks locked dependencies, builds and formats the solution on Linux and Windows, and runs the full Compose suite on Linux. [Test projects](tests/README.md) · [CI checks and release evidence](.github/GITHUB_GUIDE.md#checks-in-the-workflow)

## Project structure

| Path | Contents |
| --- | --- |
| [`src/`](src/README.md) | Gateway, three service hosts, and the shared technical Messaging and Transport components. |
| [`contracts/`](contracts/) | Provider-owned OpenAPI and Protobuf, and the versioned message schema. |
| [`infra/`](infra/) | Docker Compose, image definitions, local setup and database bootstrap. |
| [`tests/`](tests/README.md) | Unit, architecture and integration projects. |
| [`docs/`](docs/README.md) | Architecture, decisions, engineering rules, asset and learning guides. |
| [`.github/`](.github/GITHUB_GUIDE.md) | CI, review template and repository instructions. |

## Technical documentation

[Architecture](docs/ARCHITECTURE.md) · [Architecture decisions](docs/adr/README.md) · [Learning guide](docs/LEARNING_GUIDE.md) · [Engineering guidelines](docs/engineering-guidelines.md) · [Container image audit](docs/IMAGE_AUDIT.md)

## Related Projects

- [ArchitecturePatterns](https://github.com/BugFactoryX/ArchitecturePatterns) — Compare seven runnable .NET order management designs, including a Modular Monolith and Event-Driven Architecture, before exploring independently deployed services in this lab.

## Roadmap

Later work covers broader resilience qualification, key rotation and mTLS, a collector and dashboard stack, extended fault exercises and an interactive console. The [roadmap](docs/ROADMAP.md) records implementation, local validation and publication prerequisites.

## Contributing

Start with the approved scope and the [contribution workflow](CONTRIBUTING.md). Use the [engineering guidelines](docs/engineering-guidelines.md) for verification and independent review requirements.

## License

MIT is the proposed project license. The project copyright holder and grant are pending confirmation. The [third-party notices](THIRD-PARTY-NOTICES.md) contain the license and attribution for material derived from DesignPatterns.
