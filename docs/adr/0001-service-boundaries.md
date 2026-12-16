# ADR 0001 — Service boundaries

**Decision status** — Accepted design.

**Implementation status** — Orders, Inventory, and Payments have separate deployable hosts, data models, and migrations in ETAP 3.

## Context

The lab needs a complete checkout and real independent failure domains. Concurrent stock operations and uncertain payment outcomes have distinct invariants and recovery behavior. [Architecture overview](../ARCHITECTURE.md#service-boundaries)

## Decision

Use Orders, Inventory, and Payments as separately deployable business contexts. Orders owns the order, offer snapshots, and checkout coordination. Inventory owns stock and its reservation lifecycle. Payments owns simulated authorization and reversal. YARP provides the entry point, Keycloak provides identity, and the Console exercises the application through its contracts. Source references follow the service and data boundaries in [DIST-001 and DIST-002](../engineering-guidelines.md#service-boundaries-and-data-ownership).

## Alternatives considered

- A single application process would simplify setup and remove the cross-process failure domains required by the core lessons.
- Defining Catalog, Shipping, or Notification up front would expand persistence, orchestration, and the test matrix. They can support later lessons once they have a distinct business lifecycle.

## Consequences

The dependency graph and every cross-context operation have a named owner. Each owner must maintain compatibility across versions. Payments uses synthetic operations and data. A later service extraction requires a documented boundary and migration decision.

## Verification

From ETAP 3, inspect the project graph and the independent host and migration boundaries. In ETAP 6, run checkout across separate processes and restart one participant while preserving progress and its local invariants.
