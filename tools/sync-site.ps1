# Render the static Pages artifact. Keep the checked-in version usable for offline previews.
[CmdletBinding()]
param(
    [string] $Site = (Join-Path $PSScriptRoot '../site'),
    [string] $ReleaseTag,
    [ValidateRange(1, 60)] [int] $Attempts = 1
)

$ErrorActionPreference = 'Stop'
$indexPath = Join-Path $Site 'index.html'
$html = Get-Content -LiteralPath $indexPath -Raw
$stable = '^v(\d+\.\d+\.\d+)$'
$baseline = [regex]::Match($html, '"softwareVersion": "(\d+\.\d+\.\d+)"').Groups[1].Value
if (!$baseline) { throw 'Missing stable softwareVersion in index.html' }
$minimum = [version]$baseline
if ($ReleaseTag -cmatch $stable -and [version]$Matches[1] -gt $minimum) {
    $minimum = [version]$Matches[1]
}

$packages = @(
    'Lolitacoding.Nacos',
    'Lolitacoding.Nacos.AspNetCore',
    'Lolitacoding.Nacos.Extensions.Configuration',
    'Lolitacoding.Nacos.Extensions.DependencyInjection',
    'Lolitacoding.Nacos.Extensions.ServiceDiscovery'
)
$tags = git tag --list 'v*'
if ($LASTEXITCODE) { throw 'Could not list release tags' }
$candidates = foreach ($tag in $tags) {
    if ($tag -cmatch $stable -and [version]$Matches[1] -ge $minimum) { [version]$Matches[1] }
}
if (!$candidates) { throw "Missing release tags at or above v$minimum" }

# NuGet indexes the five packages independently, sometimes minutes after publishing.
for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
    try {
        $available = $candidates | Sort-Object -Descending
        foreach ($package in $packages) {
            $id = $package.ToLowerInvariant()
            $index = Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/$id/index.json" -TimeoutSec 20
            $available = @($available | Where-Object { $index.versions -contains $_.ToString() })
            if (!$available) { throw "Waiting for $package at v$minimum or later" }
        }
        $version = $available[0].ToString()
        break
    } catch {
        if ($attempt -eq $Attempts) { throw }
        Write-Warning $_
        Start-Sleep -Seconds 30
    }
}

foreach ($package in $packages) {
    if (!$html.Contains("https://www.nuget.org/packages/$package/$baseline")) {
        throw "Missing NuGet link for $package"
    }
}
# Match whole version literals only. Server versions and code examples use independent values.
$prefix = '(?:Lolitacoding\.Nacos |"softwareVersion": "|<span>v|--version |五个包均已发布 |[?]v=|nuget\.org/packages/Lolitacoding\.Nacos[.A-Za-z]*/|releases/tag/v)'
$pattern = '(?<=' + $prefix + ')' + [regex]::Escape($baseline) + '(?![\d.])'
foreach ($file in 'index.html', '404.html') {
    $path = Join-Path $Site $file
    $content = Get-Content -LiteralPath $path -Raw
    $content -creplace $pattern, $version | Set-Content -LiteralPath $path -NoNewline -Encoding utf8
}
$map = Join-Path $Site 'sitemap.xml'
$date = [DateTime]::UtcNow.ToString('yyyy-MM-dd')
(Get-Content -LiteralPath $map -Raw) -replace '<lastmod>.*?</lastmod>', "<lastmod>$date</lastmod>" |
    Set-Content -LiteralPath $map -NoNewline -Encoding utf8
Write-Host "Pages release: v$version"
