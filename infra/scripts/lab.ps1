[CmdletBinding()]
param(
    [ValidateSet('Prepare', 'Up', 'Status', 'Down', 'Reset', 'CheckTestProject')]
    [string] $Action = 'Up',

    [ValidatePattern('^distributed-systems-lab(?:-[a-z0-9][a-z0-9-]{0,29})?$')]
    [string] $ProjectName = 'distributed-systems-lab',

    [ValidateRange(1024, 65535)]
    [int] $IdentityPort = 8443,

    [switch] $CoreServices,

    [ValidateRange(1024, 65535)]
    [int] $GatewayPort = 7443
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$localRoot = Join-Path $repositoryRoot '.local'
$stateDirectory = Join-Path $localRoot $ProjectName
$composeFile = Join-Path $repositoryRoot 'infra/compose.yaml'
$isWindowsHost = $env:OS -eq 'Windows_NT'
$minimumDockerMajorVersion = 28

function Invoke-RequiredProcess {
    param([string] $Executable, [string[]] $Arguments)

    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$([IO.Path]::GetFileName($Executable)) failed with exit code $LASTEXITCODE."
    }
}

function Resolve-LocalDockerHost {
    $context = ''
    $endpoint = ''
    if ($env:DOCKER_CONTEXT) {
        $context = $env:DOCKER_CONTEXT
    }
    elseif ($env:DOCKER_HOST) {
        $endpoint = $env:DOCKER_HOST
    }
    else {
        $context = Invoke-RequiredProcess -Executable 'docker' -Arguments @('context', 'show')
    }

    if ($context) {
        $endpoint = Invoke-RequiredProcess -Executable 'docker' -Arguments @(
            'context', 'inspect', '--format', '{{.Endpoints.docker.Host}}', '--', $context)
    }

    if ($endpoint -cnotmatch '^npipe:////[.]/pipe/[A-Za-z0-9._-]+$|^unix:///(?!/)[^\s]+$') {
        throw 'Select a local Docker Engine Unix socket or Docker Desktop named pipe before running the lab.'
    }
    return $endpoint
}

function Invoke-LabDocker {
    param([string[]] $Arguments)

    $previousContext = $env:DOCKER_CONTEXT
    try {
        $env:DOCKER_CONTEXT = $null
        Invoke-RequiredProcess -Executable 'docker' -Arguments (@('--host', $dockerEndpoint) + $Arguments)
    }
    finally {
        $env:DOCKER_CONTEXT = $previousContext
    }
}

function Assert-ComposeOwnership {
    $containers = @(Invoke-LabDocker -Arguments @('container', 'ls', '--all',
        '--filter', "label=com.docker.compose.project=$ProjectName",
        '--format', '{{.ID}}|{{.Label "io.distributedsystemslab.workspace"}}'))
    foreach ($container in $containers) {
        $identifier, $owner = $container.Split('|', 2)
        if ($owner -cne $workspaceId) {
            throw "Docker container '${identifier}' for project '${ProjectName}' belongs to another workspace or has no lab owner. Choose a different project name."
        }
    }

    foreach ($resource in @('network', 'volume')) {
        # Compose can reuse a pre-existing named network or volume even without project labels.
        $entries = @(Invoke-LabDocker -Arguments @($resource, 'ls', '--format',
            '{{.Name}}|{{.Label "com.docker.compose.project"}}|{{.Label "io.distributedsystemslab.workspace"}}'))
        foreach ($entry in $entries) {
            $identifier, $project, $owner = $entry.Split('|', 3)
            $claimsProject = $project -ceq $ProjectName -or $identifier.StartsWith("${ProjectName}_", [StringComparison]::Ordinal)
            if ($claimsProject -and $owner -cne $workspaceId) {
                throw "Docker ${resource} '${identifier}' for project '${ProjectName}' belongs to another workspace or has no lab owner. Choose a different project name."
            }
        }
    }
}

function Assert-StatePath {
    param([string] $Path)

    if (Test-Path -LiteralPath $Path) {
        $item = Get-Item -LiteralPath $Path -Force
        if (!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Expected a normal local state directory at $Path."
        }
    }
}

function Protect-StateDirectory {
    [void][IO.Directory]::CreateDirectory($stateDirectory)
    if ($isWindowsHost) {
        $acl = [Security.AccessControl.DirectorySecurity]::new()
        $acl.SetAccessRuleProtection($true, $false)

        $owner = [Security.Principal.WindowsIdentity]::GetCurrent().User
        $system = [Security.Principal.SecurityIdentifier]::new('S-1-5-18')
        foreach ($identity in @($owner, $system)) {
            $rule = [Security.AccessControl.FileSystemAccessRule]::new(
                $identity, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow')
            $acl.AddAccessRule($rule)
        }
        $directory = [IO.DirectoryInfo]::new($stateDirectory)
        [IO.FileSystemAclExtensions]::SetAccessControl($directory, $acl)
    }
    else {
        Invoke-RequiredProcess -Executable 'chmod' -Arguments @('700', '--', $stateDirectory)
    }
}

function Initialize-Secrets {
    $secretNames = @(
        'postgres_admin', 'orders_migrator', 'orders_runtime', 'inventory_migrator',
        'inventory_runtime', 'payments_migrator', 'payments_runtime', 'identity_database',
        'orders_broker', 'inventory_broker', 'payments_broker', 'identity_admin', 'identity_probe',
        'orders_service', 'orders_automation', 'other_automation', 'read_automation', 'interactive_learner',
        'expiry_automation', 'inventory_probe', 'oidc_bootstrap', 'oidc_provisioner'
    )
    $generator = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        foreach ($name in $secretNames) {
            $file = Join-Path $stateDirectory $name
            if (Test-Path -LiteralPath $file) {
                $item = Get-Item -LiteralPath $file -Force
                if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
                    [IO.File]::ReadAllText($file) -cnotmatch '^[0-9a-f]{64}$') {
                    throw "Invalid local credential file for $name."
                }
                continue
            }

            $bytes = [byte[]]::new(32)
            $generator.GetBytes($bytes)
            $value = [BitConverter]::ToString($bytes).Replace('-', '').ToLowerInvariant()
            [IO.File]::WriteAllText($file, $value, [Text.UTF8Encoding]::new($false))
            if (!$isWindowsHost) {
                # Read-only mounts must be readable by the container's service UID.
                Invoke-RequiredProcess -Executable 'chmod' -Arguments @('644', '--', $file)
            }
        }
    }
    finally {
        $generator.Dispose()
    }
}

function Resolve-OpenSsl {
    $openssl = Get-Command openssl -ErrorAction SilentlyContinue
    if ($openssl) {
        return $openssl.Source
    }
    if ($isWindowsHost) {
        $git = Get-Command git.exe -ErrorAction SilentlyContinue
        if ($git) {
            $gitInstall = Split-Path -Parent (Split-Path -Parent $git.Source)
            $bundled = Join-Path $gitInstall 'usr/bin/openssl.exe'
            if (Test-Path -LiteralPath $bundled -PathType Leaf) {
                return $bundled
            }
        }
    }
    throw 'Install OpenSSL or use Git for Windows with its bundled OpenSSL.'
}

function Test-CertificatePair {
    param([string] $Certificate, [string] $Key, [int] $MinimumDays)

    if (!(Test-Path -LiteralPath $Certificate -PathType Leaf) -or !(Test-Path -LiteralPath $Key -PathType Leaf)) {
        return $false
    }

    try {
        $pair = [Security.Cryptography.X509Certificates.X509Certificate2]::CreateFromPemFile($Certificate, $Key)
        try {
            $now = [DateTime]::UtcNow
            return $pair.NotBefore.ToUniversalTime() -le $now -and $pair.NotAfter.ToUniversalTime() -gt $now.AddDays($MinimumDays)
        }
        finally {
            $pair.Dispose()
        }
    }
    catch [Security.Cryptography.CryptographicException] {
        return $false
    }
}

function Initialize-LabCertificate {
    param([string] $Service, [string] $Hostname, [string] $SubjectAltNames)

    $caCertificate = Join-Path $stateDirectory 'root-ca.crt'
    $caKey = Join-Path $stateDirectory 'root-ca.key'
    $certificate = Join-Path $stateDirectory "$Service.crt"
    $key = Join-Path $stateDirectory "$Service.key"
    foreach ($path in @($caCertificate, $caKey, $certificate, $key)) {
        if ((Test-Path -LiteralPath $path) -and
            ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "A certificate path points outside the isolated state directory: $path."
        }
    }

    $openssl = Resolve-OpenSsl
    $reuseCa = Test-CertificatePair -Certificate $caCertificate -Key $caKey -MinimumDays 31
    if ($reuseCa -and (Test-CertificatePair -Certificate $certificate -Key $key -MinimumDays 1)) {
        & $openssl verify -CAfile $caCertificate -purpose sslserver -verify_hostname $Hostname $certificate 2>$null | Out-Null
        if ($LASTEXITCODE -eq 0) {
            return
        }
    }

    $staging = Join-Path $stateDirectory ('cert-' + [Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($staging)
    $stagedCa = Join-Path $staging 'root-ca.crt'
    $stagedCaKey = Join-Path $staging 'root-ca.key'
    $stagedCertificate = Join-Path $staging 'identity.crt'
    $stagedKey = Join-Path $staging 'identity.key'
    $request = Join-Path $staging 'identity.csr'
    $extensions = Join-Path $staging 'identity-extensions.cnf'
    try {
        if (!$isWindowsHost) {
            Invoke-RequiredProcess -Executable 'chmod' -Arguments @('700', '--', $staging)
        }
        if ($reuseCa) {
            [IO.File]::Copy($caCertificate, $stagedCa)
            [IO.File]::Copy($caKey, $stagedCaKey)
        }
        else {
            Invoke-RequiredProcess -Executable $openssl -Arguments @(
                'req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '90',
                '-subj', '/CN=DistributedSystemsLab Local CA', '-addext', 'basicConstraints=critical,CA:TRUE',
                '-addext', 'keyUsage=critical,keyCertSign,cRLSign', '-keyout', $stagedCaKey, '-out', $stagedCa
            ) 2>$null
        }

        Invoke-RequiredProcess -Executable $openssl -Arguments @(
            'req', '-new', '-newkey', 'rsa:2048', '-nodes', '-subj', "/CN=$Hostname",
            '-keyout', $stagedKey, '-out', $request
        ) 2>$null
        $certificateExtensions = @"
basicConstraints=critical,CA:FALSE
subjectAltName=$SubjectAltNames
extendedKeyUsage=serverAuth
"@
        [IO.File]::WriteAllText($extensions, $certificateExtensions, [Text.UTF8Encoding]::new($false))
        Invoke-RequiredProcess -Executable $openssl -Arguments @(
            'x509', '-req', '-in', $request, '-CA', $stagedCa, '-CAkey', $stagedCaKey,
            '-set_serial', ('0x' + [Guid]::NewGuid().ToString('N')), '-days', '30',
            '-extfile', $extensions, '-out', $stagedCertificate
        ) 2>$null
        Invoke-RequiredProcess -Executable $openssl -Arguments @(
            'verify', '-CAfile', $stagedCa, '-purpose', 'sslserver', '-verify_hostname', $Hostname, $stagedCertificate
        ) | Out-Null
        if (!$isWindowsHost) {
            Invoke-RequiredProcess -Executable 'chmod' -Arguments @('644', '--', $stagedKey, $stagedCertificate, $stagedCa)
        }

        if (!$reuseCa) {
            [IO.File]::Move($stagedCaKey, $caKey, $true)
            [IO.File]::Move($stagedCa, $caCertificate, $true)
        }
        [IO.File]::Move($stagedKey, $key, $true)
        [IO.File]::Move($stagedCertificate, $certificate, $true)
    }
    finally {
        foreach ($file in @($stagedCa, $stagedCaKey, $stagedCertificate, $stagedKey, $request, $extensions)) {
            [IO.File]::Delete($file)
        }
        [IO.Directory]::Delete($staging)
    }
}
Assert-StatePath -Path $localRoot
Assert-StatePath -Path $stateDirectory

if (($Action -eq 'Reset' -or $Action -eq 'CheckTestProject') -and
    !$ProjectName.StartsWith('distributed-systems-lab-test-', [StringComparison]::Ordinal)) {
    throw 'Reset and integration tests require a disposable distributed-systems-lab-test-* project.'
}

if ($Action -ne 'Prepare') {
    $dockerEndpoint = Resolve-LocalDockerHost
    if ((Invoke-LabDocker -Arguments @('info', '--format', '{{.OSType}}')) -cne 'linux') {
        throw 'The local lab requires the Docker Linux engine.'
    }
    if ($Action -eq 'Up' -or $Action -eq 'CheckTestProject') {
        $engineVersion = Invoke-LabDocker -Arguments @('version', '--format', '{{.Server.Version}}')
        # Older engines may route a loopback-published port to other hosts on the same link.
        if ($engineVersion -notmatch '^v?(\d+)\.' -or [int]$Matches[1] -lt $minimumDockerMajorVersion) {
            throw "Docker Engine $minimumDockerMajorVersion or later is required for loopback port isolation."
        }
    }
    $workspacePath = $repositoryRoot
    if ($isWindowsHost) {
        $workspacePath = $workspacePath.ToUpperInvariant()
    }
    $workspaceId = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes($workspacePath)))
    Assert-ComposeOwnership
}

if ($Action -eq 'Prepare' -or $Action -eq 'Up') {
    Protect-StateDirectory
    Initialize-Secrets
    Initialize-LabCertificate -Service identity -Hostname localhost -SubjectAltNames 'DNS:localhost,DNS:identity,IP:127.0.0.1'
    if ($CoreServices) {
        Initialize-LabCertificate -Service orders -Hostname orders -SubjectAltNames 'DNS:orders'
        Initialize-LabCertificate -Service inventory -Hostname inventory -SubjectAltNames 'DNS:inventory'
        Initialize-LabCertificate -Service gateway -Hostname localhost -SubjectAltNames 'DNS:localhost,IP:127.0.0.1'
    }
}

if ($Action -eq 'Prepare') {
    Write-Output "Local state is ready at $stateDirectory."
    return
}

$env:DSL_STATE_DIR = $stateDirectory.Replace('\', '/')
$env:DSL_IDENTITY_PORT = $IdentityPort.ToString([Globalization.CultureInfo]::InvariantCulture)
$env:DSL_GATEWAY_PORT = $GatewayPort.ToString([Globalization.CultureInfo]::InvariantCulture)
$env:DSL_WORKSPACE_ID = $workspaceId
$env:DSL_CORE_IDENTITY_BOOTSTRAP = $CoreServices.IsPresent.ToString().ToLowerInvariant()
$identityCertificate = Join-Path $stateDirectory 'identity.crt'
$env:DSL_IDENTITY_CERT_REVISION = if (Test-Path -LiteralPath $identityCertificate -PathType Leaf) {
    (Get-FileHash -LiteralPath $identityCertificate -Algorithm SHA256).Hash
}
else {
    'unprepared'
}
foreach ($service in @('orders', 'inventory', 'gateway')) {
    $tlsCertificate = Join-Path $stateDirectory "$service.crt"
    if (Test-Path -LiteralPath $tlsCertificate -PathType Leaf) {
        $variable = "DSL_$($service.ToUpperInvariant())_CERT_REVISION"
        [Environment]::SetEnvironmentVariable($variable, (Get-FileHash -LiteralPath $tlsCertificate -Algorithm SHA256).Hash)
    }
}
$composeArguments = @('compose', '--project-name', $ProjectName, '--file', $composeFile)
if ($Action -in @('Down', 'Reset', 'Status')) {
    # Keep the wildcard with its option so PowerShell passes it to Compose without path expansion.
    $composeArguments += '--profile=*'
}
elseif ($CoreServices) {
    $composeArguments += @('--profile', 'core')
}
switch ($Action) {
    'Up' {
        $upArguments = @('up', '--detach', '--wait', '--wait-timeout', '300')
        if ($CoreServices) {
            $upArguments += '--build'
        }
        try {
            Invoke-LabDocker -Arguments ($composeArguments + $upArguments)
        }
        catch {
            if (!$CoreServices) {
                throw
            }
            $status = Invoke-LabDocker -Arguments ($composeArguments + @(
                'ps', '--all', '--format', 'json', 'identity-provision')) | ConvertFrom-Json
            if (!$status -or $status.Service -cne 'identity-provision' -or $status.ExitCode -ne 42) {
                throw
            }
            # Keycloak only accepts the startup bootstrap service for a new master realm.
            Invoke-LabDocker -Arguments ($composeArguments + @('stop', 'identity'))
            Invoke-LabDocker -Arguments ($composeArguments + @(
                'run', '--rm', '--no-deps', '-T', 'identity', 'bootstrap-provisioner'))
            Invoke-LabDocker -Arguments ($composeArguments + $upArguments)
        }
    }
    'Status' {
        Invoke-LabDocker -Arguments ($composeArguments + @('ps', '--all'))
    }
    'Down' {
        Invoke-LabDocker -Arguments ($composeArguments + @('down'))
    }
    'Reset' {
        $fixtureLabels = @(
            '--filter', "label=io.distributedsystemslab.test-project=$ProjectName",
            '--filter', "label=io.distributedsystemslab.workspace=$workspaceId")
        $fixtureList = @('container', 'ls', '-aq') + $fixtureLabels
        $fixtures = @(Invoke-LabDocker -Arguments $fixtureList)
        foreach ($fixture in $fixtures) {
            try {
                Invoke-LabDocker -Arguments @('container', 'rm', '--force', '--volumes', '--', $fixture)
            }
            catch {
                # The daemon can already have removed a fixture whose last test ended.
                if (Invoke-LabDocker -Arguments ($fixtureList + @('--filter', "id=$fixture"))) {
                    throw
                }
            }
        }
        Invoke-LabDocker -Arguments ($composeArguments + @('down', '--volumes'))
    }
    'CheckTestProject' {
        $running = @(Invoke-LabDocker -Arguments ($composeArguments + @('ps', '--status', 'running', '--format', '{{.Service}}')))
        foreach ($service in @('postgres', 'rabbitmq', 'identity')) {
            if ($service -cnotin $running) {
                throw "Start disposable project '${ProjectName}' before running the integration tests. Service '${service}' is missing."
            }
        }
        @{ dockerHost = $dockerEndpoint; workspaceId = $workspaceId; identityCertificate = $env:DSL_IDENTITY_CERT_REVISION } |
            ConvertTo-Json -Compress
    }
}
