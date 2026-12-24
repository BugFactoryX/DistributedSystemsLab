# ADR 0004 — RabbitMQ messaging

**Decision status** — Accepted design.

**Implementation status** — RabbitMQ starts with service-scoped credentials, durable direct exchanges and quorum queues. The three business owners use the [messaging v1 contract](../../contracts/messaging/v1/README.md) with local Outbox and Inbox state.

## Context

Checkout needs asynchronous commands and outcomes that survive process restart and illustrate redelivery, lost confirmations, and dead lettering.

## Decision

Use a supported RabbitMQ 4.x release and the native .NET client 7.x, pinned together during implementation. Use durable exchanges and quorum queues for the core durable paths. Start with one local broker node as the failure domain. Publish from Transactional Outbox with stable identities, publisher confirms and required routing checks. Apply Transactional Inbox at the consumer and acknowledge after durable processing. Classify retryable errors, use bounded durable delays, and send terminal failures to a governed dead-letter route. Document the effective dead-letter transfer guarantees and per-aggregate ordering assumptions. [Messaging rules](../engineering-guidelines.md#distributed-state-and-messaging)

## Alternatives considered

- Synchronous service calls would make the happy path easier to follow while binding checkout progress to caller and dependency availability.
- Kafka can teach partitions, offsets, and replay in a separate comparison. RabbitMQ exposes the core queue, routing, and acknowledgement behavior directly.

## Consequences

The broker and participating stores jointly establish the documented at-least-once conditions. A repeated delivery can be observed independently of its business effect. The core broker can recover from a restart with persisted volume state. Replicated availability requires a separate topology and evidence. [RabbitMQ confirmation semantics](https://www.rabbitmq.com/docs/confirms) · [Quorum queues](https://www.rabbitmq.com/docs/quorum-queues)

## Verification

The [Compose build](../../infra/compose.yaml) keeps the RabbitMQ 4.4.1 Alpine distribution and upgrades the three affected BusyBox packages from Alpine 3.25. The authorization fixture uses the same project image as the broker. [Image audit](../IMAGE_AUDIT.md)

The [messaging integration suite](../../tests/DistributedSystemsLab.IntegrationTests/Messaging/DistributedMessagingTests.cs) uses a real broker and owner databases to exercise confirmation ambiguity, unroutable messages, consumer crashes, redelivery and dead-letter routing. It checks the owning stores for one business effect when RabbitMQ delivers a message again, and verifies recovery across broker and database outages.
