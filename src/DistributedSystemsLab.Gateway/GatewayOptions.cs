namespace DistributedSystemsLab.Gateway;

internal sealed class GatewayOptions
{
    public const string SectionName = "Gateway";
    public Uri? OrdersAddress { get; set; }

    public bool IsValid()
    {
        return OrdersAddress is { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0 } &&
            OrdersAddress.AbsolutePath == "/";
    }
}
