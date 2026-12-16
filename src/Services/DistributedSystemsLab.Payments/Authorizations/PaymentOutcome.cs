namespace DistributedSystemsLab.Payments.Authorizations;

public enum PaymentOutcome
{
    Authorized,
    Declined,
    Reversed,
    Conflict,
    InvalidRequest
}
