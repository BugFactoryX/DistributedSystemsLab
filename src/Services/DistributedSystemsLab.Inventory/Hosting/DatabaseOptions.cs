namespace DistributedSystemsLab.Inventory.Hosting;

internal sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    private const int DefaultPostgreSqlPort = 5432;
    private const int MaximumPort = 65535;

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = DefaultPostgreSqlPort;

    public string Password { get; set; } = string.Empty;

    public bool IsValid()
    {
        return !string.IsNullOrWhiteSpace(Host) && Port is > 0 and <= MaximumPort &&
            !string.IsNullOrWhiteSpace(Password);
    }

    public string CreateConnectionString(bool migrate)
    {
        return new NpgsqlConnectionStringBuilder
        {
            Host = Host,
            Port = Port,
            Database = "inventory",
            Username = migrate ? "inventory_migrator" : "inventory_runtime",
            Password = Password
        }.ConnectionString;
    }
}
