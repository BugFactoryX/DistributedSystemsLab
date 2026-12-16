namespace DistributedSystemsLab.Orders.Placement;

public enum OrderOutcome
{
    Accepted,
    Conflict,
    InvalidRequest,
    OfferUnavailable,
    InvalidOfferCurrency,
    MixedCurrencies,
    NonPayableTotal
}
