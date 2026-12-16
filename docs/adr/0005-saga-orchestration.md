# ADR 0005 — Saga orchestration

**Decision status** — Accepted design.

**Implementation status** — Orders persists the checkout saga and its event timeline. Inventory and Payments use their existing operation locks and owner tables to commit forward changes or durable closure. The [end-to-end suite](../../tests/DistributedSystemsLab.IntegrationTests/Saga/OrderSagaTests.cs) exercises the HTTPS, RabbitMQ and PostgreSQL entry points.

## Context

Orders, Inventory, and Payments each commit independently. A successful checkout must establish stock allocation and simulated authorization despite restarts, duplicate messages, and ambiguous replies.

## Decision

Orders coordinates a durable saga. Its local transaction writes the next state and Outbox command. For a successful checkout it reserves stock, authorizes simulated payment, commits the stock allocation, and confirms the order. The saga uses durable deadlines and assigns a stable reservation or payment operation ID before dispatch. Forward commands, closure commands, compensation, and reconciliation use the owner's same operation ID across retries and redeliveries. [Saga and local transaction rules](../engineering-guidelines.md#distributed-state-and-messaging)

### Cancellation and late delivery

1. Orders commits the cancellation transition and its Outbox requests to close every reservation or payment operation whose forward command may have been issued. Once cancellation starts, the saga stops scheduling forward steps.
2. The owner serializes the forward command and closure on the same operation ID. A database uniqueness constraint and a transactional state check resolve competing attempts, including concurrent creation of a previously unseen operation. If closure wins, the owner persists a cancellation tombstone or equivalent terminal record even when the operation is unseen. Later `ReserveStock`, `CommitStock`, and `AuthorizePayment` commands for the closed operation leave business state unchanged.
3. If the forward command wins, the owner releases the stock or reverses the simulated authorization before recording closure. The terminal owner state, any business effect or compensation, the Inbox decision, and the outbound closure result commit in one local transaction. Duplicate closure and compensation requests return the recorded outcome without applying another business change. Restart and reconciliation read the persisted outcome by operation ID.
4. Orders enters `Cancelled` only after every relevant owner confirms durable closure and any applied effect has been verified as compensated. A lookup finding no operation leaves the saga pending until the owner records closure. Unresolved closure or compensation remains visible as `NeedsAttention`.

Retain owner closure records and message deduplication state for the full supported replay window, including delayed delivery, retries, and dead-letter replay. Reject commands outside that window at the owning boundary and prune closure records only when late forward commands can no longer be accepted.

### Timeouts and reconciliation

The order acceptance transaction creates the initial saga. Results, owner cancellation requests and due work take the same PostgreSQL transaction lock on the order ID. The deadline worker skips contended locks during the current scan so unrelated due orders can proceed. The saga's version also protects writes. Each result must name the same-order Outbox command, the stable operation and the expected outcome. A valid result for a past step is recorded in the Inbox without advancing the saga.

Each forward step persists a 45-second response deadline and allows up to three response windows before starting closure. When the prior command is still waiting for transport, its relay owns the retry. Once it is confirmed or has a terminal transport failure, reconciliation can issue a fresh message with the same operation ID. The owner returns the persisted outcome for an already applied operation. New messages reference the preceding command or the business result that caused them. The deadline worker resumes the preceding command's persisted trace context when available.

Orders checks closure after 8, 16 and 32 seconds from the preceding check. If proof is still missing, the order enters `NeedsAttention` and Orders reconciles the unresolved operations once per minute. Each pass considers at most 16 due orders and keeps at most one delivery-pending command per unresolved owner. The UTC deadline, attempts, version, and required acknowledgements survive restarts. A delayed or reissued closure result can complete the order after recovery.

### Upgrade and recovery

Apply the Checkout v1 broker bindings and run the new Inventory and Payments builds before activating the Orders saga in a staged deployment. Stop the old Orders writer before applying its migration. The local Compose broker topology label recreates the broker container when applying checkout bindings while retaining its named volume. Existing v1 messages still use the same routes and payload shapes.

The Orders migration creates saga state for each existing pending order and keeps its original reservation command. It preserves any already issued payment operation ID. If the recorded authorization terms differ from the immutable order terms, Orders closes the recorded operation and the stock reservation before declaring cancellation. Orders checks the originating authorization's amount and currency before accepting a reply that can advance the order. A missing result can be recovered using the original business operation ID. Applying the migration requires the existing order and its initial command to agree. Once a saga has advanced, downgrading the Orders schema requires a coordinated restore of the pre-upgrade owner stores and broker state. The migration rejects a direct downgrade at that point. [Messaging v1 contracts](../../contracts/messaging/v1/README.md)

## Alternatives considered

- Choreography suits a later lesson in collaboration between event consumers. A durable coordinator gives learners one place to inspect checkout progress, deadlines, and outstanding compensation.
- A distributed database transaction would require a shared transaction mechanism and would obscure the local ownership and ambiguous side effects the scenario demonstrates.

## Consequences

The caller sees pending progress and terminal results asynchronously. The coordinator requires explicit handling for lost outcomes, late events, and manual reconciliation. Each service keeps its own business decisions and local transaction.

## Verification

In ETAP 6, observe confirmation, a declined payment after reservation, an unknown outcome, and a restart during compensation across independent hosts. Check the owning databases and public state to verify allocation, authorization, release, and reversal. Run these cancellation regressions against the real owner databases and local message broker.

| Case | Expected evidence |
| --- | --- |
| Cancellation before original command delivery | Hold the original command. Verify a lookup finding no operation leaves Orders pending. Deliver closure first and verify the owner commits a terminal record for the unseen operation before Orders enters `Cancelled`. |
| Late `ReserveStock` after saga cancellation | Deliver the delayed reservation after Orders reaches `Cancelled`. Verify inventory quantities and reservations remain unchanged and Orders stays cancelled. |
| Late `AuthorizePayment` after saga cancellation | Deliver the delayed authorization after Orders reaches `Cancelled`. Verify no simulated authorization is created and Orders stays cancelled. |
| Concurrent forward command and closure | Exercise both commit orders. Verify closure-first prevents the business effect, and forward-first compensates it before terminal closure. Check that the owner transition, local effect, and closure result agree. |
| Duplicate cancellation and compensation | Redeliver requests and retry the same operation with distinct message IDs. Verify the owner reports the same closure outcome and stock release or authorization reversal occurs at most once. |
| Owner restart followed by late delivery | Restart Inventory or Payments after durable closure, then deliver the delayed forward command within the supported replay window. Verify the closure record survives and the command produces no new business effect. |
