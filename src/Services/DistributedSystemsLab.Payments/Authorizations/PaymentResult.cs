namespace DistributedSystemsLab.Payments.Authorizations;

public sealed record PaymentResult(Guid OperationId, PaymentOutcome Outcome);
