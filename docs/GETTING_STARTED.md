# Getting started

## Prerequisites

Use PowerShell 7.4 or later, OpenSSL, and Docker Engine 28 or later. Run the engine on Linux or use Docker Desktop with the WSL 2 Linux engine on Windows. The script can use the OpenSSL bundled with Git for Windows. Compose 2.23.1 or later provides the inline realm configuration. Check the client, the running engine, and the SDK from the repository root. [Docker loopback port isolation](https://docs.docker.com/engine/network/port-publishing/#publishing-ports)

```powershell
docker version
docker compose version
dotnet --version
```

The [global.json file](../global.json) pins SDK `10.0.405`. For an isolated installation, extract the platform-specific archive into `.local/dotnet/10.0.405` and add that directory before other SDKs on the shell's `PATH`. Verify the archive checksum before extracting it. [Microsoft .NET 10 SDK downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)

## Start the local infrastructure

```powershell
./infra/scripts/lab.ps1 -Action Up
./infra/scripts/lab.ps1 -Action Status
```

PostgreSQL and RabbitMQ stay on private Docker networks. Keycloak listens at `https://localhost:8443`. The script stores generated credentials and certificates under ignored `.local/distributed-systems-lab/`. Use that project's `root-ca.crt` as the trust root for a local client. `Down` stops the lab and preserves its data volumes. [Local deployment decision](adr/0002-docker-compose-orchestration.md)

The broker build needs the Alpine 3.25 package repository for the three pinned BusyBox packages. The core build also needs NuGet. For a retained lab, stop the old services with `Down` first. Back up the PostgreSQL and RabbitMQ volumes together with the corresponding local state before starting the new images. A rollback after a realm migration requires the matching backup. [Image audit](IMAGE_AUDIT.md)

## Run the infrastructure tests

Use a disposable Compose project and separate loopback ports for the service suite. Keep the script and tests on the same project and ports. Run the tests after a successful locked restore and Release build.

```powershell
$env:DSL_TEST_PROJECT = 'distributed-systems-lab-test-local'
$env:DSL_TEST_IDENTITY_PORT = '18443'
$env:DSL_TEST_GATEWAY_PORT = '17443'
dotnet restore DistributedSystemsLab.slnx --locked-mode --source https://api.nuget.org/v3/index.json "-warnaserror:NU1900,NU1903,NU1904"
if ($LASTEXITCODE -ne 0) { throw 'Locked restore or NuGet audit failed.' }
dotnet build DistributedSystemsLab.slnx -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
$lab = @{
    ProjectName = $env:DSL_TEST_PROJECT
    IdentityPort = $env:DSL_TEST_IDENTITY_PORT
    GatewayPort = $env:DSL_TEST_GATEWAY_PORT
}
try {
    ./infra/scripts/lab.ps1 -Action Up -CoreServices @lab
    dotnet test --solution DistributedSystemsLab.slnx -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Release tests failed.' }
}
finally {
    ./infra/scripts/lab.ps1 -Action Reset @lab
}
```

Choose a fresh `distributed-systems-lab-test-*` project name and unused ports for each run. `Reset` removes that project's containers and volumes after checking the local Docker endpoint and workspace ownership. Generated credentials and certificates remain in the ignored project directory. To run one demonstration, substitute its [test command](SCENARIO_INDEX.md) for the full suite inside the `try` block.

## Start the core services

Run `./infra/scripts/lab.ps1 -Action Up -CoreServices` to build the service images and apply each service's migrations before its host starts. Run `./infra/scripts/lab.ps1 -Action Status` to see the migration exits and host readiness. The internal `/health/live` and `/health/ready` endpoints use port 8080 inside each service container. The database, broker, and service ports stay on private networks.

The migration job mounts its service's migration credential. The host mounts the runtime credential and checks its database independently. Orders and Inventory seed `LAB-BOOK` and `LAB-PEN` as synthetic lab data.

The Gateway listens at `https://localhost:7443`. Trust the local project's `root-ca.crt` in the client. A lab automation client can request a token from the realm's OIDC token endpoint using client credentials. `lab-orders` uses the generated `orders_automation` credential and can create and read its own orders. The `lab-interactive` PKCE client accepts the registered redirect `http://127.0.0.1:49152/callback`. Its synthetic learner uses the generated `interactive_learner` credential.

Create an order with `POST /api/v1/orders`, one `Idempotency-Key` header and the `orders.write` scope. Follow the returned `Location` with `orders.read` to get its status or append `/events` for its history. The `orders.read` scope also grants access to `GET /api/v1/catalog`, `GET /api/v1/catalog/{sku}/availability` and `GET /openapi/v1.json`.

The order owner can request cancellation with `POST /api/v1/orders/{orderId}/cancel` and `orders.write`. Follow its `Location` until the order is `Cancelled` or requires attention. A confirmed order returns `409 Conflict` to a cancellation request. The [saga decision](adr/0005-saga-orchestration.md#timeouts-and-reconciliation) explains how the lab recovers pending work.

Each Orders instance allows eight simultaneous availability requests and returns a structured `503` once all slots are occupied. An admitted request shares a five-second budget across token acquisition and the Inventory gRPC call. Orders returns a structured `504` when that budget expires. The checkout route has its own execution path and can accept orders while Inventory is unavailable.

The first core startup configures the synthetic clients and scopes through a temporary Keycloak master-realm service account. Later starts use a dedicated service account in the lab realm. When a retained pre-ETAP 4 database has neither account, the script stops its Keycloak container briefly to bootstrap the service account against the same database and continues startup.

See the [GitHub check map](../.github/GITHUB_GUIDE.md#checks-in-the-workflow) for the CI commands and the [roadmap](ROADMAP.md) for later stages.
