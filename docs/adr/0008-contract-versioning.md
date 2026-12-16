# ADR 0008 — Contract versioning

**Decision status** — Accepted design.

**Implementation status** — Orders publishes its [OpenAPI v1 contract](../../contracts/openapi/orders/v1.json). Inventory owns the [Protobuf v1 availability contract](../../contracts/grpc/inventory/v1/availability.proto). Orders consumes the generated gRPC client. RabbitMQ commands and events use the [v1 envelope schema](../../contracts/messaging/v1/envelope.schema.json).

## Context

Independent services and automation must tolerate staggered deployments and queued older messages. Callers need predictable changes to routes, schemas, identities, and error behavior.

## Decision

Keep provider-owned OpenAPI specifications for versioned REST paths, provider-owned Protobuf specifications for versioned gRPC packages, and versioned schemas for RabbitMQ commands and events. Command semantics belong to the receiving service and published event facts to the producer. Use a CloudEvents envelope for event identity and type. Keep message and logical operation identity stable for retries and compatible representations. Prefer backward-compatible additions. Breaking changes receive a new major contract version, a supported overlap, fixture coverage, and a documented retirement decision. [Contract engineering rules](../engineering-guidelines.md#api-and-message-contracts) · [CloudEvents specification](https://github.com/cloudevents/spec/blob/main/cloudevents/spec.md)

## Alternatives considered

- Shared implementation assemblies simplify in-repository refactoring and can force a coordinated deployment across service owners.
- Runtime-only wire contracts reduce checked-in material. Provider and consumer compatibility then depends on tests discovering the effective contract.

## Consequences

Providers and consumers maintain compatible fixtures for the supported migration window. Build-time generated clients may consume owner-controlled contracts. Replay and dual publication require deduplication by stable business operation. Reserve removed Protobuf field numbers.

## Verification

Current checks compare the generated Inventory provider and Orders consumer descriptors, exercise additive and legacy messaging payloads, compare runtime route names and producer identities with the v1 schema, and inspect the published Orders OpenAPI contract through the live Gateway. End-to-end replay tests check stable logical identities. Qualify new major versions with explicit overlap and retirement evidence. [Test projects](../../tests/README.md)
