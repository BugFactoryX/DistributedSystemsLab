# Test projects

Run the service suite against a disposable lab using the [local setup and test commands](../docs/GETTING_STARTED.md#run-the-infrastructure-tests). Unit and architecture tests also run independently on Windows or Linux. [Test instructions](AGENTS.md) · [Verification rules](../docs/engineering-guidelines.md#verification-and-review)

| Project | Evidence |
| --- | --- |
| [`DistributedSystemsLab.UnitTests`](DistributedSystemsLab.UnitTests/) | Order fingerprinting, inventory and payment invariants, JWT validation and versioned messaging payloads. |
| [`DistributedSystemsLab.ArchitectureTests`](DistributedSystemsLab.ArchitectureTests/) | Deployable and persistence ownership, shared project dependency direction, gRPC descriptor compatibility and consistency between messaging routes and the v1 schema. |
| [`DistributedSystemsLab.IntegrationTests`](DistributedSystemsLab.IntegrationTests/) | Real PostgreSQL migrations and business operations, RabbitMQ routing and recovery, Keycloak OIDC over trusted TLS, published HTTP/gRPC contracts and end-to-end checkout, compensation and recovery. |

Live tests can restart shared services. Run them with a dedicated test project and the matching ports. The [scenario index](../docs/SCENARIO_INDEX.md) names the individual test selectors for demonstrations. [CI checks](../.github/GITHUB_GUIDE.md#checks-in-the-workflow)
