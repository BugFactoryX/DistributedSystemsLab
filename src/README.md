# Source tree

Orders, Inventory and Payments run as separate hosts. Each owns its data model, migration history and business operations. [Service boundaries](../docs/ARCHITECTURE.md#service-boundaries)

| Path | Owner |
| --- | --- |
| [`Services/`](Services/) | The Orders, Inventory and Payments service hosts. |
| [`DistributedSystemsLab.Gateway/`](DistributedSystemsLab.Gateway/) | HTTPS YARP public entry point and route policies. |
| [`DistributedSystemsLab.Transport/`](DistributedSystemsLab.Transport/) | Shared TLS and bearer-token validation for the Gateway and service hosts. |
| [`DistributedSystemsLab.Messaging/`](DistributedSystemsLab.Messaging/) | Versioned envelopes and routing metadata, EF persistence and RabbitMQ workers. |

The service startup code lives in each project's `Hosting/` folder. Message handlers sit with the workflows they coordinate in [Orders Saga](Services/DistributedSystemsLab.Orders/Saga/), [Inventory Reservations](Services/DistributedSystemsLab.Inventory/Reservations/) and [Payments Authorizations](Services/DistributedSystemsLab.Payments/Authorizations/).

```text
DistributedSystemsLab.Messaging/
├── Contracts/    Envelope, DTOs and routing metadata
├── Persistence/  Inbox, Outbox and EF mappings
├── RabbitMq/     Broker options, consumer, relay and retry
├── MessagingRegistration.cs
└── MessagingTelemetry.cs
```

The public messaging types and EF model types keep their qualified names across the folder layout. The RabbitMQ consumer and relay also keep their existing logger categories. Internal broker options and retry code use the `RabbitMq` namespace, and the internal Outbox store uses `Persistence`. Both technical projects are dependency leaves in the solution. [Wire contract ownership](../contracts/AGENTS.md) · [Dependency rules](../docs/engineering-guidelines.md#architecture-and-dependency-boundaries)

The [editor settings](../.editorconfig) retain the original namespace in seven files flagged by IDE0130. The contract and persistence types have existing callers and EF mappings. The two workers use `ILogger<T>`, so renaming their namespaces changes the log categories. The [architecture test](../tests/DistributedSystemsLab.ArchitectureTests/ServiceBoundaryTests.cs) checks the qualified names. The remaining files use the repository's normal namespace policy.

The [console scope](DistributedSystemsLab.Console/AGENTS.md) covers the planned interactive console and CLI.
