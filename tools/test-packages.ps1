<#
.SYNOPSIS
    Checks the active package pairs and runs a separate single-reference app per package.
.EXAMPLE
    pwsh ./tools/test-packages.ps1 -Packages ./artifacts/packages
.EXAMPLE
    pwsh ./tools/test-packages.ps1 -FromNuGet -Version 0.3.0-preview.1
.EXAMPLE
    pwsh ./tools/test-packages.ps1 -Packages ./artifacts/ai-release -AIOnly
.EXAMPLE
    pwsh ./tools/test-packages.ps1 -FromNuGet -AIOnly -Version 0.3.0
#>
[CmdletBinding(DefaultParameterSetName = 'Local')]
param(
    [Parameter(ParameterSetName = 'Local')]
    [string] $Packages = (Join-Path $PSScriptRoot '../artifacts'),
    [Parameter(ParameterSetName = 'Local')]
    [string] $DependencySource = 'https://api.nuget.org/v3/index.json',
    [Parameter(ParameterSetName = 'NuGet', Mandatory)]
    [switch] $FromNuGet,
    [Parameter(ParameterSetName = 'Local')]
    [Parameter(ParameterSetName = 'NuGet', Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string] $Version,
    [switch] $AIOnly
)

$ErrorActionPreference = 'Stop'
$core = 'Lolitacoding.Nacos'
$ai = "$core.Extensions.AI"
$cases = [ordered]@{
    $core = @'
var services = new ServiceCollection();
services.AddNacosHostedService(NacosModules.Config);
services.AddHealthChecks().AddNacosHealthCheck(NacosModules.Naming);
'@
    'Lolitacoding.Nacos.Extensions.Configuration' = @'
using Lolitacoding.Nacos.Extensions.Configuration;
using Microsoft.Extensions.Configuration;
var services = new ServiceCollection();
var configuration = new ConfigurationBuilder().AddNacosConfiguration(options =>
{
    options.Client.ServerAddresses = ["http://127.0.0.1:8848"];
    options.DataIds = ["appsettings.json"];
});
if (configuration.Sources.Count != 1) throw new Exception("Missing configuration source");
'@
    'Lolitacoding.Nacos.Extensions.ServiceDiscovery' = @'
using Lolitacoding.Nacos.Extensions.ServiceDiscovery;
var services = new ServiceCollection();
services.AddNacosServiceDiscovery();
'@
    'Lolitacoding.Nacos.AspNetCore' = @'
using Lolitacoding.Nacos.AspNetCore;
var services = new ServiceCollection();
services.AddNacosServiceRegistration(options => options.ServiceName = "consumer");
'@
}

# The original 0.3.0 release has four packages. Its AI adapter is released independently;
# keep the original release verifiable and opt into the independent adapter with -AIOnly.
if ($AIOnly -or !$FromNuGet -or [version]($Version.Split('-')[0]) -gt [version]'0.3.0') {
    $cases[$ai] = @'
using Lolitacoding.Nacos.AI;
using Lolitacoding.Nacos.Extensions.AI;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
var services = new ServiceCollection();
services.AddNacosAI();
var prompt = new NacosPrompt { Template = "Hello {{name}}" };
ChatMessage message = prompt.ToChatMessage(new Dictionary<string, string?> { ["name"] = "Nacos" });
if (message.Role != ChatRole.System || message.Text != "Hello Nacos") throw new Exception("Prompt adaptation failed");
if (!services.Any(service => service.ServiceType == typeof(NacosMcpClientFactory))) throw new Exception("Missing MCP factory");
if (services.Any(service => service.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService))) throw new Exception("AI registration must stay on demand");
_ = typeof(McpClient);
_ = typeof(NacosMcpSession);
'@
}
if ($AIOnly) { $cases = [ordered]@{ $ai = $cases[$ai] } }

function Test-Archive([string] $Id, [string] $Extension) {
    $file = Join-Path $Packages "$Id.$Version.$Extension"
    $archive = [IO.Compression.ZipFile]::OpenRead($file)
    try {
        $binary = if ($Extension -eq 'snupkg') { 'pdb' } else { 'dll' }
        $binaries = @($archive.Entries.FullName -match '\.(dll|pdb)$')
        if ($binaries.Count -ne 1 -or $binaries[0] -cne "lib/net11.0/$Id.$binary" -or
            !$archive.GetEntry($binaries[0]).Length) {
            throw "Unexpected assembly or symbol list in $file"
        }
        $reader = [IO.StreamReader]::new($archive.GetEntry("$Id.nuspec").Open())
        try { $metadata = ([xml]$reader.ReadToEnd()).package.metadata } finally { $reader.Dispose() }
        if ($metadata.id -cne $Id -or $metadata.version -cne $Version) {
            throw "Package identity mismatch in $file"
        }
        if ($Extension -eq 'nupkg' -and ($metadata.readme -cne 'README.md' -or !$archive.GetEntry('README.md').Length)) {
            throw "Missing README in $file"
        }

        $dependencies = $metadata.dependencies.group.dependency
        $internal = @($dependencies | Where-Object { $_.id -like 'Lolitacoding.Nacos*' })
        if ($Id -eq $core) {
            if ($internal.Count) { throw "Unexpected adapter dependency in $file" }
        } elseif ($internal.Count -ne 1 -or $internal[0].id -cne $core -or $internal[0].version -cne $Version) {
            throw "Expected exactly $core $Version as the SDK dependency in $file"
        }
        $frameworks = @($metadata.frameworkReferences.group.frameworkReference.name)
        if (($frameworks -contains 'Microsoft.AspNetCore.App') -ne ($Id -eq "$core.AspNetCore") -or
            ($dependencies.id -contains 'YamlDotNet') -ne ($Id -eq "$core.Extensions.Configuration") -or
            ($dependencies.id -contains 'Microsoft.Extensions.ServiceDiscovery') -ne ($Id -eq "$core.Extensions.ServiceDiscovery") -or
            ($dependencies.id -contains 'Microsoft.Extensions.AI') -ne ($Id -eq "$core.Extensions.AI") -or
            ($dependencies.id -contains 'ModelContextProtocol.Core') -ne ($Id -eq "$core.Extensions.AI")) {
            throw "Unexpected framework, YAML, service discovery or AI dependency in $file"
        }
        if ($Extension -eq 'nupkg') {
            $size = (Get-Item -LiteralPath $file).Length
            Write-Host "$Id $Version - $size bytes, $($dependencies.Count) nuspec dependencies"
        }
    } finally {
        $archive.Dispose()
    }
}

if ($FromNuGet) {
    $sources = '<packageSources><clear/><add key="nuget" value="https://api.nuget.org/v3/index.json"/></packageSources>'
} else {
    $Packages = (Resolve-Path -LiteralPath $Packages).Path
    if (Test-Path -LiteralPath (Join-Path $Packages 'Lolitacoding.Nacos.Extensions.DependencyInjection.dll')) {
        throw "Retired DI assembly present in $Packages"
    }
    $files = @(Get-ChildItem -LiteralPath $Packages -File | Where-Object { $_.Extension -in '.nupkg', '.snupkg' })
    if ($files.Count -ne 2 * $cases.Count) { throw "Expected exactly $($cases.Count) package pairs in $Packages" }
    if (!$Version) {
        $versionPackage = if ($AIOnly) { $ai } else { $core }
        $versionPattern = '^{0}\.(\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?)\.nupkg$' -f [regex]::Escape($versionPackage)
        $main = @($files.Name -cmatch $versionPattern)
        if ($main.Count -ne 1) {
            throw "Could not determine the $versionPackage package version"
        }
        $Version = [regex]::Match($main[0], $versionPattern).Groups[1].Value
    }
    foreach ($id in $cases.Keys) {
        Test-Archive $id 'nupkg'
        Test-Archive $id 'snupkg'
    }
    Write-Host "Verified $($cases.Count) package pairs at $Version."

    # Exact package source patterns win over the wildcard, even if this version is already live.
    $localPatterns = ($cases.Keys | ForEach-Object {
        '<package pattern="' + [Security.SecurityElement]::Escape($_) + '"/>'
    }) -join ''
    $sources = @"
  <packageSources>
    <clear/>
    <add key="local" value="$([Security.SecurityElement]::Escape($Packages))"/>
    <add key="dependencies" value="$([Security.SecurityElement]::Escape($DependencySource))"/>
  </packageSources>
  <packageSourceMapping>
    <packageSource key="local">$localPatterns</packageSource>
    <packageSource key="dependencies"><package pattern="*"/></packageSource>
  </packageSourceMapping>
"@
}

# Keep the projects outside the repository so Directory.Build.props, central versions and project
# references cannot mask a missing package dependency. Use a fresh global packages directory.
$scratch = [IO.Directory]::CreateTempSubdirectory('nacos-consumers-').FullName
try {
    $config = Join-Path $scratch 'NuGet.Config'
    "<configuration>$sources</configuration>" | Set-Content -LiteralPath $config -Encoding utf8
    $cache = Join-Path $scratch 'packages'
    foreach ($id in $cases.Keys) {
        Write-Host "Testing the $id consumer..."
        $dir = (New-Item -ItemType Directory -Path (Join-Path $scratch $id)).FullName
        $project = Join-Path $dir 'Consumer.csproj'
        @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup><PackageReference Include="$id" Version="[$Version]" /></ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8
        @"
using Lolitacoding.Nacos;
using Lolitacoding.Nacos.Client;
using Lolitacoding.Nacos.Config;
using Lolitacoding.Nacos.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
$($cases[$id])
services.AddNacos(options => options.ServerAddresses = ["http://127.0.0.1:8848"]);
await using var provider = services.BuildServiceProvider();
var client = provider.GetRequiredService<NacosClient>();
await client.ConnectModulesAsync(NacosModules.None);
if (!ReferenceEquals(client.Config, provider.GetRequiredService<INacosConfigClient>()) ||
    client.GetServerStatus(NacosModules.Config) != NacosServerStatus.Down ||
    client.GetServerStatus(NacosModules.Naming) != NacosServerStatus.Down)
{
    throw new Exception("Expected one inactive root client");
}
if (provider.GetService<HealthCheckService>() is { } health &&
    (await health.CheckHealthAsync()).Status != HealthStatus.Unhealthy)
{
    throw new Exception("An inactive required module must fail readiness");
}
"@ | Set-Content -LiteralPath (Join-Path $dir 'Program.cs') -Encoding utf8

        dotnet restore $project --configfile $config --packages $cache --no-http-cache --disable-build-servers
        if ($LASTEXITCODE) { throw "Restore failed for $id" }
        $assets = Get-Content -LiteralPath (Join-Path $dir 'obj/project.assets.json') -Raw | ConvertFrom-Json -AsHashtable
        $expected = @("$core/$Version")
        if ($id -ne $core) { $expected += "$id/$Version" }
        $resolved = @($assets.libraries.Keys -like 'Lolitacoding.Nacos*')
        if (Compare-Object $expected $resolved -CaseSensitive) { throw "Unexpected Nacos dependency graph for $id" }

        dotnet build $project -c Release --no-restore --disable-build-servers
        if ($LASTEXITCODE) { throw "Build failed for $id" }
        $output = Join-Path $dir 'bin/Release/net11.0'
        $assemblies = @(Get-ChildItem -LiteralPath $output -Filter 'Lolitacoding.Nacos*.dll' -Name)
        $expectedAssemblies = $expected.Replace("/$Version", '.dll')
        if (Compare-Object $expectedAssemblies $assemblies -CaseSensitive) { throw "Unexpected SDK assemblies for $id" }
        dotnet (Join-Path $output 'Consumer.dll')
        if ($LASTEXITCODE) { throw "Execution failed for $id" }
    }
    Write-Host "All $($cases.Count) consumers passed at $Version."
} finally {
    $path = (Resolve-Path -LiteralPath $scratch).Path
    if ((Split-Path $path -Parent) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        (Split-Path $path -Leaf) -like 'nacos-consumers-*') {
        Remove-Item -LiteralPath $path -Recurse -Force
    }
}
