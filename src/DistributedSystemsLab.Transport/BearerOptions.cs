namespace DistributedSystemsLab.Transport;

public sealed class BearerOptions
{
    public const string SectionName = "Bearer";

    public Uri? Issuer { get; set; }
    public Uri? Discovery { get; set; }

    internal bool IsValid()
    {
        return IsHttps(Issuer) && IsHttps(Discovery);
    }

    private static bool IsHttps(Uri? uri)
    {
        return uri is { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0 };
    }
}
