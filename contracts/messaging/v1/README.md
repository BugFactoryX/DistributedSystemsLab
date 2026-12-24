# Messaging v1

The [JSON schema](envelope.schema.json) describes the CloudEvents 1.0 messages that traverse the private RabbitMQ vhost `lab`. AMQP uses persistent delivery, content type `application/cloudevents+json`, and the CloudEvent type as the direct-exchange routing key and the AMQP type.

| Routing key | Writer and exchange | Consumer and queue | Contract owner |
| --- | --- | --- | --- |
| `lab.inventory.reserve-stock.v1` | Orders on `lab.orders.out` | Inventory on `lab.inventory.in` | Inventory |
| `lab.inventory.stock-reserved.v1` and `lab.inventory.stock-rejected.v1` | Inventory on `lab.inventory.out` | Orders on `lab.orders.in` | Inventory |
| `lab.payments.authorize-payment.v1` | Orders on `lab.orders.out` | Payments on `lab.payments.in` | Payments |
| `lab.payments.payment-authorized.v1` and `lab.payments.payment-declined.v1` | Payments on `lab.payments.out` | Orders on `lab.orders.in` | Payments |
| `lab.inventory.commit-stock.v1` and `lab.inventory.close-stock.v1` | Orders on `lab.orders.out` | Inventory on `lab.inventory.in` | Inventory |
| `lab.inventory.stock-committed.v1`, `lab.inventory.stock-commit-rejected.v1` and `lab.inventory.stock-closed.v1` | Inventory on `lab.inventory.out` | Orders on `lab.orders.in` | Inventory |
| `lab.payments.close-payment.v1` | Orders on `lab.orders.out` | Payments on `lab.payments.in` | Payments |
| `lab.payments.payment-closed.v1` | Payments on `lab.payments.out` | Orders on `lab.orders.in` | Payments |

The CloudEvent ID is the original Outbox record ID and becomes the AMQP message ID. The order ID is the subject and correlation ID. The command carries a separate stable operation ID. A reply uses the consumed message ID as its causation ID and carries the owner's stable operation ID. W3C trace context is optional for pre-messaging records and is propagated for current requests. Readers allow additive fields. Each mapped property must occur once at most, including case variants. Changing business data under an existing message ID is a contract error.

The Orders acceptance transaction retains its original Outbox row and business operation ID. The relay maps older Pascal-case reservation payloads to the v1 JSON form when publishing. Inventory writes a result after checking its own recorded reservation. Payments owns the simulated decision and approves positive totals up to 5,000 minor currency units. It declines larger amounts. Orders records valid replies in its Inbox and uses the expected result for the current saga step.

`CommitStock`, `CloseStock` and `ClosePayment` carry the immutable order and operation IDs of the corresponding reservation or authorization. Inventory reports `committed` after allocating the reservation, or `not-reserved`, `insufficient-stock` or `closed` if allocation cannot proceed. Closure replies with `closed` only after the owner has durably accepted the closure and compensated any applied effect. The same outcome covers a durable tombstone for a previously unseen operation. An invalid or foreign operation reaches the governed failure path without changing the owner state.

The checkout routes extend v1. The reservation and authorization routes retain their original payloads and outcomes. An ETAP 6 Inventory or Payments host can process ETAP 5 commands. Apply the broker bindings and run both new owners before activating the ETAP 6 Orders coordinator, since older owners cannot process the new routes.

Every owner has a durable quorum queue and a durable dead-letter queue. Only the owner role can publish to its exchange and consume its queue. The broker assigns terminal or exhausted deliveries to the owner's dead-letter route. A DLQ entry can be delivered more than once. The broker uses confirmed at-least-once transfer from the source quorum queue and retains dead letters if the destination cannot accept them.

A publisher must observe routing and confirmation before recording publication. An expired lease can cause the same message ID to be published again. The consumer commits its Inbox decision, any owner-side effect, and any reply Outbox record in the same PostgreSQL transaction before acknowledging RabbitMQ. A retry applies the recorded Inbox outcome for that message ID. A command retried under another message ID is also subject to the owner's operation-level idempotency and closure rules.

An unavailable broker or ambiguous publisher confirm leaves a durable retry with exponential delay and jitter. An unroutable row has a terminal failure after six attempts. A repair can verify the route and resume the same identity from the owning Outbox. Consumers persist their next retry time and use broker-delayed redelivery as a fallback during database outages. The source queues cap failed deliveries at eight and enforce bounded backlog with publisher rejection.

Inventory and Payments bind an operation ID to its order in the owner transaction. A later command for another order is rejected. Orders checks the result against the same-order originating Outbox command and its operation ID. The replay window is the lifetime of the intact local PostgreSQL and RabbitMQ volumes. The lab retains the deduplication and operation records throughout that window. Resetting a disposable project ends its replay guarantee.

The local broker operator owns DLQ disposition. First record the queue, reason, and message identity, then verify the binding and the receiving owner's state before approving a replay. Use a short-lived diagnostic client scoped to read that dead-letter queue and write to the original producer exchange. Republish the original event body, version, routing key, message ID, correlation ID, and causation ID. Keep the previous dead-letter counters in the operator record. Confirm mandatory routing and broker acceptance before acknowledging the DLQ copy. If the publication remains uncertain, leave the original copy available for another controlled attempt. Replay eligible messages for the same operation in their original causal order. Consumers may still observe interleaved or delayed deliveries.
