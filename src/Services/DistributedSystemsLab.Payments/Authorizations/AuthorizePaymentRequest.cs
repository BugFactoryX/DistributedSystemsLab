namespace DistributedSystemsLab.Payments.Authorizations;

public sealed record AuthorizePaymentRequest(Guid OperationId, long AmountMinor, string Currency, PaymentSimulation Simulation)
{
    private const int CurrencyLength = 3;

    public bool IsValid()
    {
        return OperationId != Guid.Empty && AmountMinor > 0 &&
            Currency is { Length: CurrencyLength } && Currency.All(char.IsAsciiLetterUpper) &&
            Enum.IsDefined(Simulation);
    }
}
