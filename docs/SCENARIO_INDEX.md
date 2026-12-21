# Scenario index

These exercises use the real service hosts and synthetic lab data. Start the disposable core-services project and build the solution with the [integration test setup](GETTING_STARTED.md#run-the-infrastructure-tests). To run one exercise, substitute its selector in this command.

```powershell
dotnet test --project tests/DistributedSystemsLab.IntegrationTests/DistributedSystemsLab.IntegrationTests.csproj -c Release --no-build -- --filter-method '*SuccessfulOrderConfirmsOnlyAfterPaymentAndStockAllocationAsync'
```

## Inventory availability

The [service communication test](../tests/DistributedSystemsLab.IntegrationTests/Communication/ServiceCommunicationTests.cs) pauses Inventory and observes a bounded HTTP gateway timeout for the gRPC availability query. It resumes Inventory and verifies recovery. Selector `*AvailabilityReportsTheRealGrpcDeadlineAndRecoversAfterInventoryResumesAsync`.

## Message duplication

The [distributed messaging test](../tests/DistributedSystemsLab.IntegrationTests/Messaging/DistributedMessagingTests.cs) delivers the same message again and verifies one Inbox record and one stock reservation effect. Selector `*PublishedMessagesAreRoutedAndDeliveryDuplicatesHaveOneBusinessEffectAsync`.

## Checkout happy

The [checkout test](../tests/DistributedSystemsLab.IntegrationTests/Saga/OrderSagaTests.cs) submits an authorized REST request and follows the order to `Confirmed`. It inspects the durable payment authorization, allocation and order history. Selector `*SuccessfulOrderConfirmsOnlyAfterPaymentAndStockAllocationAsync`.

## Payment refusal

The [compensation test](../tests/DistributedSystemsLab.IntegrationTests/Saga/OrderSagaTests.cs) covers stock shortage and payment decline. It verifies a terminal `Cancelled` order and durable closure for each issued operation. Selector `*InventoryShortageAndPaymentDeclineCloseEveryIssuedOperationAsync`.

<a name="lost-payment-outcome"></a>

## Delayed stock outcome

The [reconciliation test](../tests/DistributedSystemsLab.IntegrationTests/Saga/OrderSagaTests.cs) withholds the `StockReserved` outcome after Inventory commits. It checks recovery under the original reservation operation ID and verifies that the delayed result leaves the confirmed order unchanged with a single stock allocation. Selector `*AWithheldBusinessResponseIsReconciledByStableOperationBeforeTheOriginalArrivesAsync`.

## Recovery evidence and later exercises

Two [messaging tests](../tests/DistributedSystemsLab.IntegrationTests/Messaging/DistributedMessagingTests.cs) exercise a consumer crash after Inbox commit and an unrecorded publisher confirmation after relay restart. The dedicated learner-facing failure catalog is planned for ETAP 10. Broader overload qualification is part of ETAP 7. The full correlated trace exercise with collectors and dashboards is part of ETAP 9.

[Learning guide](LEARNING_GUIDE.md) · [Scenario template](SCENARIO_TEMPLATE.md) · [Implementation roadmap](ROADMAP.md#implementation-etaps)
