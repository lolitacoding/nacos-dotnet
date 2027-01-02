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

$tags = git tag --list 'v*'
if (!$?) { throw 'Could not list release tags' }
$candidates = foreach ($tag in $tags) {
    if ($tag -cmatch $stable -and [version]$Matches[1] -ge $minimum) { [version]$Matches[1] }
}
if (!$candidates) { throw "Missing release tags at or above v$minimum" }

# Never overwrite the previous deployment with an older version on a partial index response.
$latest = $candidates | Sort-Object -Descending | Select-Object -First 1
$version = $latest.ToString()
$legacy = $latest -lt [version]'0.3.0'
$withAI = $latest -gt [version]'0.3.0'
$packages = @(
    'Lolitacoding.Nacos'
    'Lolitacoding.Nacos.AspNetCore'
    'Lolitacoding.Nacos.Extensions.Configuration'
    'Lolitacoding.Nacos.Extensions.ServiceDiscovery'
    if ($legacy) { 'Lolitacoding.Nacos.Extensions.DependencyInjection' }
    if ($withAI) { 'Lolitacoding.Nacos.Extensions.AI' }
)

# Each package gets its own NuGet index. Wait for the complete set for this stable tag.
for ($attempt = 1; $attempt -le $Attempts; $attempt++) {
    try {
        foreach ($package in $packages) {
            $id = $package.ToLowerInvariant()
            $index = Invoke-RestMethod "https://api.nuget.org/v3-flatcontainer/$id/index.json" -TimeoutSec 20
            if ($index.versions -cnotcontains $version) { throw "Waiting for $package at v$version" }
        }
        break
    } catch {
        if ($attempt -eq $Attempts) { throw }
        Write-Warning $_
        Start-Sleep -Seconds 30
    }
}

# Keep the checked-in 0.2 site usable offline. Switch the examples and package table together
# when the corresponding release is indexed, including on a manual deployment.
if (!$legacy) {
    $html = $html -creplace '(?s)<!-- before-0\.3 -->.*?<!-- /before-0\.3 -->', ''
    $html = $html -creplace '(?s)<!-- since-0\.3\s(.*?)-->', '$1'
    $html = $html.Replace('nacos-dotnet/blob/main/', "nacos-dotnet/blob/v$version/")
}
if ($withAI) {
    $html = $html -creplace '(?s)<!-- after-0\.3\s(.*?)-->', '$1'
    $html = $html.Replace('四个包按需安装。三个适配包各自引入主包', '五个包按需安装。四个适配包各自引入主包')
}
# Match whole version literals only. Server versions and code examples use independent values.
$prefix = '(?:Lolitacoding\.Nacos |"softwareVersion": "|<span>v|--version |[?]v=|nuget\.org/packages/Lolitacoding\.Nacos[.A-Za-z]*/|releases/tag/v|nacos-dotnet/blob/v)'
$pattern = '(?<=' + $prefix + ')' + [regex]::Escape($baseline) + '(?![\d.])'
$html = $html -creplace $pattern, $version
$expectedLinks = foreach ($package in $packages) { "https://www.nuget.org/packages/$package/$version" }
$visibleHtml = $html -creplace '(?s)<!--.*?-->', ''
$links = [regex]::Matches($visibleHtml, 'https://www\.nuget\.org/packages/Lolitacoding\.Nacos[^"]+').Value | Sort-Object -Unique
if (!$links -or (Compare-Object $expectedLinks $links -CaseSensitive)) {
    throw "NuGet links in index.html do not match the v$version package set"
}

$errorPage = Join-Path $Site '404.html'
$errorHtml = (Get-Content -LiteralPath $errorPage -Raw) -creplace $pattern, $version
$map = Join-Path $Site 'sitemap.xml'
$date = [DateTime]::UtcNow.ToString('yyyy-MM-dd')
$sitemap = (Get-Content -LiteralPath $map -Raw) -replace '<lastmod>.*?</lastmod>', "<lastmod>$date</lastmod>"
$html | Set-Content -LiteralPath $indexPath -NoNewline -Encoding utf8
$errorHtml | Set-Content -LiteralPath $errorPage -NoNewline -Encoding utf8
$sitemap | Set-Content -LiteralPath $map -NoNewline -Encoding utf8
Write-Host "Pages release: v$version"
