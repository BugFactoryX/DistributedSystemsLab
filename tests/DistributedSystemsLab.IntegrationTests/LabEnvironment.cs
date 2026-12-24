namespace DistributedSystemsLab.IntegrationTests;

internal sealed class LabEnvironment
{
    private const string TestProjectPrefix = "distributed-systems-lab-test-";
    private const int DefaultIdentityPort = 8443;
    private const int DefaultGatewayPort = 7443;
    private static readonly TimeSpan _commandTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan _cleanupTimeout = TimeSpan.FromSeconds(5);
    private readonly string _projectName;

    public LabEnvironment()
    {
        RepositoryRoot = FindRepositoryRoot();
        _projectName = Environment.GetEnvironmentVariable("DSL_TEST_PROJECT") ?? string.Empty;
        if (!_projectName.StartsWith(TestProjectPrefix, StringComparison.Ordinal) ||
            _projectName.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-'))
        {
            throw new InvalidOperationException("Set DSL_TEST_PROJECT to a disposable distributed-systems-lab-test-* project.");
        }

        IdentityPort = ResolveIdentityPort();
        StateDirectory = Path.Combine(RepositoryRoot, ".local", _projectName);
        if (!Directory.Exists(StateDirectory))
        {
            throw new InvalidOperationException("Start the local lab with infra/scripts/lab.ps1 before running integration tests.");
        }
    }

    public string RepositoryRoot { get; }
    public string ProjectName => _projectName;

    public string StateDirectory { get; }

    public int IdentityPort { get; }
    public static int GatewayPort => ResolvePort("DSL_TEST_GATEWAY_PORT", DefaultGatewayPort);

    public string DatabaseNetwork => _projectName + "_database";
    public string AvailabilityNetwork => _projectName + "_availability";

    public string SecretFile(string name)
    {
        return Path.Combine(StateDirectory, name);
    }

    public ContainerBuilder CreateProbe(LabDocker docker, string image)
    {
        // The default resource reaper opens an all-interface host port. Local fixtures remove themselves.
        return new ContainerBuilder(image)
            .WithDockerEndpoint(docker.TestcontainersHost)
            .WithCleanUp(false)
            .WithAutoRemove(true)
            .WithLabel("io.distributedsystemslab.test-project", _projectName)
            .WithLabel("io.distributedsystemslab.workspace", docker.WorkspaceId);
    }

    public Task<string> DockerAsync(LabDocker docker, CancellationToken cancellationToken, params string[] arguments)
    {
        var startInfo = CreateProcess("docker");
        startInfo.Environment.Remove("DOCKER_CONTEXT");
        startInfo.ArgumentList.Add("--host");
        startInfo.ArgumentList.Add(docker.Host);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return RunAsync(startInfo, $"Docker {arguments[0]}", cancellationToken);
    }

    public async Task<LabDocker> CheckTestProjectAsync(CancellationToken cancellationToken)
    {
        var startInfo = CreateProcess("pwsh");
        string[] arguments = ["-NoProfile", "-File", Path.Combine(RepositoryRoot, "infra", "scripts", "lab.ps1"),
            "-Action", "CheckTestProject", "-ProjectName", _projectName, "-IdentityPort",
            IdentityPort.ToString(System.Globalization.CultureInfo.InvariantCulture), "-GatewayPort",
            GatewayPort.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var output = await RunAsync(startInfo, "Disposable lab ownership check", cancellationToken);
        using var document = JsonDocument.Parse(output);
        var host = document.RootElement.GetProperty("dockerHost").GetString();
        var workspaceId = document.RootElement.GetProperty("workspaceId").GetString();
        var identityCertificate = document.RootElement.GetProperty("identityCertificate").GetString();
        if (string.IsNullOrEmpty(host) || string.IsNullOrEmpty(workspaceId) || string.IsNullOrEmpty(identityCertificate))
        {
            throw new InvalidOperationException("The ownership check did not identify a local Docker endpoint and workspace.");
        }

        return new LabDocker(host, workspaceId, identityCertificate);
    }

    public async Task<string> GetImageAsync(LabDocker docker, string service, CancellationToken cancellationToken)
    {
        var configuration = await ComposeAsync(docker, cancellationToken, "config", "--format", "json");
        using var rendered = JsonDocument.Parse(configuration);
        var image = rendered.RootElement.GetProperty("services").GetProperty(service).GetProperty("image").GetString();
        if (image is not null && image.Contains("@sha256:", StringComparison.Ordinal))
        {
            return image;
        }

        if (image != $"{_projectName}-{service}:local")
        {
            throw new InvalidOperationException($"The {service} fixture requires a pinned or project-built image.");
        }

        var deployed = await DockerAsync(docker, cancellationToken, "container", "inspect", "--format", "{{.Image}}",
            $"{_projectName}-{service}-1");
        var local = await DockerAsync(docker, cancellationToken, "image", "inspect", "--format", "{{.Id}}", image);
        if (!deployed.StartsWith("sha256:", StringComparison.Ordinal) || deployed.Trim() != local.Trim())
        {
            throw new InvalidOperationException($"The local {service} image differs from the running lab.");
        }

        return image;
    }

    public Task<string> ComposeAsync(LabDocker docker, CancellationToken cancellationToken, params string[] arguments)
    {
        var startInfo = CreateProcess("docker");
        startInfo.Environment.Remove("DOCKER_CONTEXT");
        startInfo.Environment["DSL_STATE_DIR"] = StateDirectory.Replace('\\', '/');
        startInfo.Environment["DSL_IDENTITY_PORT"] = IdentityPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        startInfo.Environment["DSL_GATEWAY_PORT"] = GatewayPort.ToString(System.Globalization.CultureInfo.InvariantCulture);
        startInfo.Environment["DSL_WORKSPACE_ID"] = docker.WorkspaceId;
        startInfo.Environment["DSL_IDENTITY_CERT_REVISION"] = docker.IdentityCertificate;
        string[] composeArguments = ["--host", docker.Host, "compose", "--project-name", _projectName,
            "--file", "infra/compose.yaml", .. arguments];
        foreach (var argument in composeArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return RunAsync(startInfo, $"Docker Compose {arguments[0]}", cancellationToken);
    }

    private ProcessStartInfo CreateProcess(string fileName)
    {
        return new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = RepositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
    }

    private static async Task<string> RunAsync(
        ProcessStartInfo startInfo, string operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_commandTimeout);
        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"{operation} could not be started.");
        var outputTask = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var errorTask = process.StandardError.ReadToEndAsync(deadline.Token);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            var streams = await Task.WhenAll(outputTask, errorTask);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"{operation} failed with exit code {process.ExitCode} " +
                    $"({streams[1].Length} diagnostic characters suppressed).");
            }

            return streams[0];
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            if (!process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    // The command exited while the cancellation was being handled.
                }
            }

            using var cleanup = new CancellationTokenSource(_cleanupTimeout);
            try
            {
                await Task.WhenAll(process.WaitForExitAsync(cleanup.Token), outputTask, errorTask);
            }
            catch (OperationCanceledException)
            {
                // Observe the canceled pipes and the bounded process wait before reporting cancellation.
            }

            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"{operation} exceeded {_commandTimeout.TotalSeconds} seconds.");
        }
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "infra", "compose.yaml")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("The infrastructure test binary is outside a lab checkout.");
    }

    private static int ResolveIdentityPort()
    {
        return ResolvePort("DSL_TEST_IDENTITY_PORT", DefaultIdentityPort);
    }

    private static int ResolvePort(string name, int defaultPort)
    {
        var configured = Environment.GetEnvironmentVariable(name);
        if (configured is null)
        {
            return defaultPort;
        }

        if (!int.TryParse(configured, out var port) || port is < 1024 or > 65535)
        {
            throw new InvalidOperationException($"{name} must be between 1024 and 65535.");
        }

        return port;
    }
}
