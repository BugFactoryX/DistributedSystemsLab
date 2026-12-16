# Learning guide

The following path is planned. Use the [scenario index](SCENARIO_INDEX.md) to check which exercises have implementation and execution evidence.

1. **Follow an accepted order.** Begin with the caller, Orders HTTP response, Inventory gRPC query, and the difference between acceptance and final success. Find the boundaries in the [architecture overview](ARCHITECTURE.md).
2. **Follow a message.** Identify its owner, version, routing, Outbox row, Inbox row, and acknowledgement. Compare a confirmed publication with a committed consumer effect. [Messaging decision](adr/0004-rabbitmq-messaging.md)
3. **Observe a business failure.** Follow a simulated payment refusal, stock release, and terminal order state. Verify the owner of every state transition. [Saga decision](adr/0005-saga-orchestration.md)
4. **Recover from an operational failure.** Observe a redelivery, a lost response, or a temporarily unavailable dependency. Compare the scenario's final state, logs and trace to its expected outcome. [Observability decision](adr/0007-opentelemetry-observability.md)
5. **Compare design choices.** Examine what changes with a read model, cache, or optional workload. Ask which invariant, fault domain, and maintenance cost the choice introduces. [Implementation roadmap](ROADMAP.md)
