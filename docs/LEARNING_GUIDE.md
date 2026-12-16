# Learning guide

Use the [scenario index](SCENARIO_INDEX.md) to select a runnable exercise. Start from the [local setup](GETTING_STARTED.md) and use only synthetic data.

1. **Follow an accepted order.** Compare the Orders acceptance receipt with the eventual result. The synchronous availability query has its own gRPC path. [Architecture overview](ARCHITECTURE.md)
2. **Follow a message.** Identify its owner, version, route, Outbox row, Inbox row and acknowledgement. Compare a confirmed publication with a committed consumer effect. [Messaging ADR](adr/0004-rabbitmq-messaging.md)
3. **Observe a business refusal.** Follow a simulated payment decline, stock release and the terminal order state. Verify who owns each state transition. [Saga ADR](adr/0005-saga-orchestration.md)
4. **Recover from an operational failure.** Run the replay or delayed-response exercise. Compare the database and order-event evidence with the expected outcome. [Scenario index](SCENARIO_INDEX.md)
5. **Compare design choices.** Consider which invariant, fault domain or maintenance cost would justify a read model, cache or optional workload. [Implementation roadmap](ROADMAP.md)
