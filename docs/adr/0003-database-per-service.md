# ADR 0003 — Database per Service

**Decision status** — Accepted design.

**Implementation status** — The PostgreSQL bootstrap and all three service migration sets are implemented. The bootstrap supplies fixture read access and the service migrations grant the exact runtime writes.

## Context

Stock, order, and payment invariants need durable local transactions. The laboratory must expose delayed cross-service state while remaining affordable to run.

## Decision

Give Orders, Inventory, and Payments exclusive ownership of separate PostgreSQL 18 databases. Use EF Core 10 with Npgsql 10 for owning persistence. Keycloak uses its own database. The default local deployment shares one physical PostgreSQL instance and isolates logical databases by role. Each service controls its own migrations and grant scope. Keep cross-service reads and writes on published contracts. [DIST-002](../engineering-guidelines.md#service-boundaries-and-data-ownership)

## Alternatives considered

- Shared tables simplify joins and transfer invariant and schema changes across owners.
- Dedicated PostgreSQL instances would isolate storage failures further. They increase core resource use and are suitable for a later isolation exercise.

## Consequences

The shared local instance is a common failure domain. An owner-scoped connection failure can still be demonstrated independently. A read model that needs multiple data sources is maintained from published data with explicit freshness and rebuild behavior. Admission can remain available while dependent work is pending if the owner's database and capacity permit it.

## Verification

### ETAP 2 infrastructure fixtures

Run the PostgreSQL bootstrap and use infrastructure integration tests against real PostgreSQL to verify database ownership and role isolation. Apply a fixture migration and verify it succeeds with the designated migration role and that access from a foreign role is rejected. This evidence qualifies bootstrap, fixture schema changes, and isolation on the shared instance.

### ETAP 3 service migrations

Apply each actual service's EF Core migrations to its own PostgreSQL database. Use migration integration tests to verify the resulting schema and constraints for each service, with the service's migration credentials and runtime permissions. A service migration claim requires evidence from that service's EF Core migration set and target schema. Use the resulting service databases to verify concurrent stock, unique operation effects, and owner-specific recovery.

The PostgreSQL 18.7 image refresh retained the Debian 13 data volume and the existing service databases. Verify an upgrade with a completed checkout and compare the order, allocation and authorization after startup. For a distribution or libc change, also qualify collation, indexes and rollback before using retained data. [Image audit](../IMAGE_AUDIT.md)
