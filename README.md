# DistributedSystemsLab

DistributedSystemsLab is a .NET 10 reference and teaching lab for a distributed order-processing system. It follows a request across independently deployed services and shows how the workflow responds to duplicate messages, lost responses, and partial failures.

**Project status** — The local lab runs a YARP Gateway, three independently deployable ASP.NET Core services, PostgreSQL, RabbitMQ and Keycloak. The .NET solution includes service, migration, infrastructure and checkout recovery checks. See the [roadmap](docs/ROADMAP.md) for the delivery sequence.

## Core services

Orders stores the acceptance receipt, saga and first Outbox record together. It confirms an order after a payment authorization and a stock allocation. Inventory reserves, allocates and releases stock. Payments simulates authorization, decline and reversal using synthetic data. Each service owns its schema and migrations. [Architecture overview](docs/ARCHITECTURE.md)

## Explore the project

- [Getting started](docs/GETTING_STARTED.md) to start the local lab and run its integration tests.
- [Learning guide](docs/LEARNING_GUIDE.md) and [scenario index](docs/SCENARIO_INDEX.md) for the planned lessons.
- [Architecture decisions](docs/adr/README.md) for the reasoning and verification plan behind each design.
- [Contributing](CONTRIBUTING.md) and [engineering guidelines](docs/engineering-guidelines.md) for the repository workflow.
- [Security](SECURITY.md) for private vulnerability reporting.

## Licensing

MIT is the proposed project license. The project copyright holder and license grant are pending confirmation before release. See the [third-party notice file](THIRD-PARTY-NOTICES.md) for the existing license and attribution for material derived from DesignPatterns.
