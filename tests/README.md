# Test projects

Run the service suite against a disposable lab using the [local setup and test commands](../docs/GETTING_STARTED.md#run-the-infrastructure-tests). Unit and architecture tests also run independently on Windows or Linux. [Test instructions](AGENTS.md) · [Verification rules](../docs/engineering-guidelines.md#verification-and-review)

| Project | Evidence |
| --- | --- |
| [`DistributedSystemsLab.UnitTests`](DistributedSystemsLab.UnitTests/) | Order fingerprinting, inventory and payment invariants, JWT validation and versioned messaging payloads. |
| [`DistributedSystemsLab.ArchitectureTests`](DistributedSystemsLab.ArchitectureTests/) | Deployable and persistence ownership, shared project dependency direction, gRPC descriptor compatibility, messaging route consistency with the v1 schema and qualified names for public messaging types and logging categories. |
| [`DistributedSystemsLab.IntegrationTests`](DistributedSystemsLab.IntegrationTests/) | Real PostgreSQL migrations and business operations, RabbitMQ routing and recovery, Keycloak OIDC over trusted TLS, published HTTP/gRPC contracts and end-to-end checkout, compensation and recovery. |

Live tests can restart shared services. Run them with a dedicated test project and the matching ports. The [scenario index](../docs/SCENARIO_INDEX.md) names the individual test selectors for demonstrations. [CI checks](../.github/GITHUB_GUIDE.md#checks-in-the-workflow)

The core service and retained-data migration tests use separate PostgreSQL containers in one xUnit collection. This prevents competing database startups while other independent collections can run in parallel. Each fixture checks ownership and reads the effective Compose image before starting its two-minute budget for container readiness, bootstrap and migrations. PostgreSQL readiness uses `pg_isready`. Fixture connections close without pooling because the container and its credentials are disposable. The broker fixture compares the local project image with the running broker before startup and checks the probe's image ID again after startup.

The [malformed delivery test](DistributedSystemsLab.IntegrationTests/Messaging/DistributedMessagingTests.cs) isolates the initial reservation command because its fault affects every command for the same order. It defers that saga's next action while it checks the broker's dead-letter queue, the Inventory Inbox, reservations and stock. Cleanup removes the fault and makes the saga due again. A finite deadline permits recovery if cleanup fails.
