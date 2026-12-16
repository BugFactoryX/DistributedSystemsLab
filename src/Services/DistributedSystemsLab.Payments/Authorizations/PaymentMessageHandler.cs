namespace DistributedSystemsLab.Payments.Authorizations;

internal sealed class PaymentMessageHandler(PaymentOperations payments, TimeProvider clock) : IMessageHandler<PaymentsDbContext>
{
    private const long DemonstrationAuthorizationLimitMinor = 5_000;

    public async Task HandleAsync(PaymentsDbContext database, MessageRoute route, MessageEnvelope message, CancellationToken cancellationToken)
    {
        var (command, kind, code) = route.Name switch
        {
            MessageRoutes.AuthorizePayment => await AuthorizeAsync(database, message, cancellationToken),
            MessageRoutes.ClosePayment => await CloseAsync(database, message, cancellationToken),
            _ => throw new InvalidMessageException("Payments does not recognize this command.")
        };
        database.Add(new ServiceOutbox(kind, new OperationResultMessage(command.OrderId, command.OperationId, code),
            message, clock.GetUtcNow()));
    }

    private async Task<(IOperationMessage Command, string Kind, string Code)> AuthorizeAsync(
        PaymentsDbContext database, MessageEnvelope message, CancellationToken cancellationToken)
    {
        var command = message.Read<AuthorizePaymentMessage>();
        var simulation = command.AmountMinor <= DemonstrationAuthorizationLimitMinor ? PaymentSimulation.Approve : PaymentSimulation.Decline;
        var outcome = await payments.AuthorizeFromMessageAsync(database, command.OrderId,
            new AuthorizePaymentRequest(command.OperationId, command.AmountMinor, command.Currency, simulation), cancellationToken);
        var code = outcome switch
        {
            PaymentOutcome.Authorized => "authorized",
            PaymentOutcome.Declined => "declined",
            PaymentOutcome.Reversed => "closed",
            _ => throw new InvalidMessageException("The authorization command conflicts with the owned operation.")
        };
        var kind = outcome == PaymentOutcome.Authorized ? MessageRoutes.PaymentAuthorized : MessageRoutes.PaymentDeclined;
        return (command, kind, code);
    }

    private async Task<(IOperationMessage Command, string Kind, string Code)> CloseAsync(
        PaymentsDbContext database, MessageEnvelope message, CancellationToken cancellationToken)
    {
        var command = message.Read<OperationReferenceMessage>();
        var outcome = await payments.ReverseInTransactionAsync(database, command.OperationId, command.OrderId, cancellationToken);
        if (outcome != PaymentOutcome.Reversed)
        {
            throw new InvalidMessageException("The closure command conflicts with the owned operation.");
        }

        return (command, MessageRoutes.PaymentClosed, "closed");
    }
}
