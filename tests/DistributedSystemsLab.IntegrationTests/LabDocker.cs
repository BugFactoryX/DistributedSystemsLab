namespace DistributedSystemsLab.IntegrationTests;

internal sealed record LabDocker(string Host, string WorkspaceId, string IdentityCertificate)
{
    // Docker.DotNet requires the named-pipe server in the URI authority.
    public string TestcontainersHost =>
        Host.Replace("npipe:////./pipe/", "npipe://./pipe/", StringComparison.Ordinal);
}
