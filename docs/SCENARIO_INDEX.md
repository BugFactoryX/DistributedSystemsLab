# Scenario index

All rows are planned during the foundation ETAP. A scenario qualifies as verified when its guide, entry point, fixture, and observed results agree. Use the [scenario template](SCENARIO_TEMPLATE.md) for a new guide.

| Scenario ID | Lesson and evidence | Earliest complete exercise | Status |
| --- | --- | --- | --- |
| `inventory-availability` | Compare an available gRPC response with a bounded timeout. | ETAP 4 | Planned |
| `message-duplication` | Observe repeated deliveries and one committed business effect. | ETAP 5 | Planned |
| `checkout-happy` | Follow the durable order to confirmed authorization and stock allocation. | ETAP 6 | Planned |
| `payment-refusal` | Observe confirmed stock release and a compensated terminal order. | ETAP 6 | Planned |
| `lost-payment-outcome` | Reconcile an unknown response using stable order and payment operation identities. | ETAP 6 | Planned |
| `dependency-backpressure` | Observe bounded processing and recovery when a dependency slows. | ETAP 7 | Planned |
| `checkout-trace` | Follow correlated HTTP, messaging, and saga telemetry. | ETAP 9 | Planned |
| `consumer-crash-before-ack` | Restart the consumer after commit and before acknowledgement. Observe redelivery and one business effect. | ETAP 10 | Planned |
| `outbox-relay-restart` | Recover pending publication and re-send uncertain delivery with a stable ID. | ETAP 10 | Planned |

[Learning guide](LEARNING_GUIDE.md) · [Implementation roadmap](ROADMAP.md#implementation-etaps)
