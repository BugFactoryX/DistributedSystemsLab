namespace DistributedSystemsLab.Orders.Communication;

internal sealed class AvailabilityOptions
{
    public const string SectionName = "Availability";
    private const int DefaultBudgetSeconds = 5;

    public Uri? Address { get; set; }
    public Uri? TokenEndpoint { get; set; }
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public int BudgetSeconds { get; set; } = DefaultBudgetSeconds;

    public bool IsValid()
    {
        return IsHttps(Address) && IsHttps(TokenEndpoint) && !string.IsNullOrWhiteSpace(ClientId) &&
            !string.IsNullOrWhiteSpace(ClientSecret) && BudgetSeconds is >= 1 and <= 15;
    }

    private static bool IsHttps(Uri? address)
    {
        return address is { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0 };
    }
}
