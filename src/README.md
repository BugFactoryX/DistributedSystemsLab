# Source tree

Orders, Inventory, and Payments run as separate hosts. Each has its own data model, migration history, and health endpoints. The approved [architecture and layout](../docs/ARCHITECTURE.md#repository-structure) describe the remaining projects.

| Path | Owner |
| --- | --- |
| [`Services/`](Services/AGENTS.md) | Orders, Inventory, and Payments service hosts, each with a separate deployable and owned business model. |
| `DistributedSystemsLab.Gateway/` | HTTPS YARP public entry point and route policies. |
| `DistributedSystemsLab.Transport/` | Shared TLS and bearer-token validation for the Gateway and service hosts. |
| `DistributedSystemsLab.Messaging/` | Versioned RabbitMQ transport, transactional Outbox relay and Inbox consumer. |
| [`DistributedSystemsLab.Console/`](DistributedSystemsLab.Console/AGENTS.md) | Planned Spectre.Console presentation, scriptable CLI and scenario registry. |

Use the [contracts scope](../contracts/AGENTS.md) for wire specifications and the [engineering guidelines](../docs/engineering-guidelines.md#architecture-and-dependency-boundaries) for dependency direction.
