# Exercise the deployment script with fixed git tags and NuGet responses, entirely offline.
$ErrorActionPreference = 'Stop'
$sync = Join-Path $PSScriptRoot 'sync-site.ps1'
$site = [IO.Directory]::CreateTempSubdirectory('nacos-pages-').FullName
$files = 'index.html', '404.html', 'sitemap.xml'
$paths = foreach ($file in $files) { Join-Path $site $file }
$requests = [Collections.Generic.List[string]]::new()
$di = 'lolitacoding.nacos.extensions.dependencyinjection'
$ai = 'lolitacoding.nacos.extensions.ai'
$config = 'lolitacoding.nacos.extensions.configuration'
$missing = $null
$offline = $false

function git { $fixtureTags }
function Invoke-RestMethod($Uri, $TimeoutSec) {
    $id = ([uri]$Uri).Segments[-2].TrimEnd('/')
    $requests.Add($id)
    if ($offline) { throw 'NuGet unavailable' }
    $versions = if ($id -eq $missing) { '0.1.0', '0.2.0' } else { '0.2.0', '0.2.1', '0.3.0', '0.3.9', '0.3.10' }
    @{ versions = $versions }
}
function Start-Sleep($Seconds) { } # Skip the normal retry delay.

function Test-Release([string] $Version, [int] $PackageCount, [string] $ReleaseTag) {
    $requests.Clear()
    & $sync -Site $site -ReleaseTag $ReleaseTag
    $html = (Get-Content -LiteralPath $paths[0] -Raw) -replace '(?s)<!--.*?-->', ''
    $errorPage = Get-Content -LiteralPath $paths[1] -Raw
    $map = Get-Content -LiteralPath $paths[2] -Raw
    $legacy = [version]$Version -lt [version]'0.3.0'
    $withAI = [version]$Version -gt [version]'0.3.0'
    if ($requests.Count -ne $PackageCount -or $requests.Contains($di) -ne $legacy -or
        $html.Contains('Extensions.DependencyInjection/') -ne $legacy -or
        $requests.Contains($ai) -ne $withAI -or
        $html.Contains('Extensions.AI/') -ne $withAI -or
        $html.Contains('client.ConnectAsync();') -ne $legacy -or
        $html.Contains('AddNacosHostedService') -eq $legacy -or
        $html.Contains('IHealthCheckPublisher') -eq $legacy -or
        $html.Contains('migration-to-0.3.0.md') -eq $legacy) {
        throw "Wrong package table, examples or index requests at v$Version"
    }
    if (!$html.Contains('"softwareVersion": "' + $Version + '"') -or
        !$html.Contains("--version $Version</code>") -or
        !$html.Contains("blob/v$Version/docs/quickstart.md") -or
        !$html.Contains("main.js?v=$Version") -or !$errorPage.Contains("styles.css?v=$Version") -or
        !$map.Contains([DateTime]::UtcNow.ToString('yyyy-MM-dd'))) {
        throw "Incomplete site update for v$Version"
    }
}

function Test-Unavailable([string] $ReleaseTag, [string] $ExpectedError) {
    $before = (Get-FileHash -LiteralPath $paths).Hash
    try {
        & $sync -Site $site -ReleaseTag $ReleaseTag -Attempts 2 -WarningAction SilentlyContinue
        throw "Unexpected deployment for $ReleaseTag"
    } catch {
        if (!$_.Exception.Message.Contains($ExpectedError)) { throw }
    }
    if (Compare-Object $before (Get-FileHash -LiteralPath $paths).Hash) {
        throw 'A failed deployment modified site files'
    }
}

try {
    foreach ($file in $files) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../site/$file") -Destination $site
    }
    $fixtureTags = @('v0.2.0', 'v0.3.0-preview.1', 'v2.0.0-beta', 'v0.4.0+build', 'v1.0', 'V1.0.0', 'ai-v9.9.9')
    Test-Release '0.2.0' 5
    Test-Release '0.2.0' 5 'ai-v9.9.9'
    $fixtureTags += 'v0.2.1'
    $missing = $di
    Test-Unavailable 'v0.2.1' 'Waiting for Lolitacoding.Nacos.Extensions.DependencyInjection'
    $missing = $null
    Test-Release '0.2.1' 5
    Test-Unavailable 'v0.3.0' 'Missing release tags'

    $fixtureTags += 'v0.3.0'
    $missing = $config
    Test-Unavailable 'v0.3.0' 'Waiting for Lolitacoding.Nacos.Extensions.Configuration'
    Test-Unavailable '' 'Waiting for Lolitacoding.Nacos.Extensions.Configuration'
    $missing = $di
    Test-Release '0.3.0' 4
    $fixtureTags += 'v0.3.10', 'v0.3.9'
    $missing = $ai
    Test-Unavailable 'v0.3.10' 'Waiting for Lolitacoding.Nacos.Extensions.AI'
    $missing = $null
    $offline = $true
    Test-Unavailable 'v0.3.10' 'NuGet unavailable'
    $offline = $false
    Test-Release '0.3.10' 5
    Write-Host 'Pages version selection and rendering passed.'
} finally {
    Remove-Item -LiteralPath $paths -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $site
}
