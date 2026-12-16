# Infrastructure and fault simulation instructions

This scope covers Compose definitions, Docker build inputs under `infra/`, environment bootstrap, and local fault tooling. Start from the [Compose decision](../docs/adr/0002-docker-compose-orchestration.md) and apply [CONFIG](../docs/engineering-guidelines.md#configuration-hard-rules), [SEC](../docs/engineering-guidelines.md#security-credentials-and-data), and [DIST-015 and DIST-016](../docs/engineering-guidelines.md#infrastructure-and-failure-simulation).

Trace configuration from its owning path through its consumers. For a failure or reset test, identify the authorized environment, the run's disposable resources, and the cleanup evidence. Open the instructions of any service or test paths affected.
