# Test projects

Run the integration suite against a disposable lab with the core services profile using the [local instructions](../docs/GETTING_STARTED.md#run-the-infrastructure-tests). Unit and architecture tests also run independently on Windows or Linux. [Test instructions](AGENTS.md) · [Verification rules](../docs/engineering-guidelines.md#verification-and-review)

| Project | Evidence |
| --- | --- |
| `DistributedSystemsLab.UnitTests` | Order fingerprint equivalence, stock bounds, and synthetic payment validation. |
| `DistributedSystemsLab.IntegrationTests` | Real PostgreSQL migrations and business operations, RabbitMQ permissions, Keycloak OIDC over trusted TLS, and live service liveness and readiness. |
| `DistributedSystemsLab.ArchitectureTests` | Separate service executables and ownership of business and persistence types. |
| `DistributedSystemsLab.ContractTests` | Planned provider and consumer fixtures for supported OpenAPI, Protobuf, and messaging wire versions. |
| `DistributedSystemsLab.EndToEndTests` | Planned Compose scenarios through versioned entry points and real identity and data paths. |

The [GitHub check map](../.github/GITHUB_GUIDE.md#planned-checks) shows when each gate can run. The [scenario index](../docs/SCENARIO_INDEX.md) identifies candidate success and recovery fixtures.
