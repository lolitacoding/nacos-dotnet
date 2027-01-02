# Exercise release identity and changelog selection entirely offline, before any package push.
$ErrorActionPreference = 'Stop'
$reader = Join-Path $PSScriptRoot 'get-release-notes.ps1'
$directory = [IO.Directory]::CreateTempSubdirectory('nacos-release-notes-').FullName
$changelog = Join-Path $directory 'CHANGELOG.md'
$metadata = Join-Path $directory 'release-notes.json'
$checks = 0

function Assert-Release([string] $Tag, [string] $Version, [bool] $AIOnly, [string] $Notes) {
    $actual = & $reader -Tag $Tag -Changelog $changelog -OutputPath $metadata
    $saved = Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json
    foreach ($release in @($actual, $saved)) {
        if ($release.Tag -cne $Tag -or $release.Version -cne $Version -or
            $release.AIOnly -isnot [bool] -or $release.AIOnly -ne $AIOnly -or
            $release.Notes -cne $Notes) {
            throw "Unexpected release metadata for $Tag"
        }
    }
    $script:checks++
}

function Assert-Rejected([string] $Tag, [string] $Message) {
    if (Test-Path -LiteralPath $metadata) { Remove-Item -LiteralPath $metadata }
    try {
        & $reader -Tag $Tag -Changelog $changelog -OutputPath $metadata | Out-Null
        throw "Unexpected success for $Tag"
    } catch {
        if (!$_.Exception.Message.Contains($Message)) { throw }
    }
    if (Test-Path -LiteralPath $metadata) { throw 'A rejected entry wrote publishable metadata' }
    $script:checks++
}

try {
    @'
# Changelog

## Unreleased

Development only.

## [AI-0.3.0](https://example.invalid/ai-v0.3.0) · 2027-01-02

AI stable notes.

### Details

Keep this subsection.

## [0.3.0](https://example.invalid/v0.3.0) · 2026-12-31

Core stable notes.

## AI-0.3.1-preview.2

AI preview notes.

## 0.3.1-preview.2

Core preview notes.
'@ | Set-Content -LiteralPath $changelog -Encoding utf8
    Assert-Release 'ai-v0.3.0' '0.3.0' $true "AI stable notes.`n`n### Details`n`nKeep this subsection."
    Assert-Release 'v0.3.0' '0.3.0' $false 'Core stable notes.'
    Assert-Release 'ai-v0.3.1-preview.2' '0.3.1-preview.2' $true 'AI preview notes.'
    Assert-Release 'v0.3.1-preview.2' '0.3.1-preview.2' $false 'Core preview notes.'
    Assert-Rejected 'ai-v0.3.1' 'Missing changelog entry for AI-0.3.1'
    Assert-Rejected 'v0.3.1' 'Missing changelog entry for 0.3.1'
    foreach ($tag in @('0.3.0', 'V0.3.0', 'AI-v0.3.0', 'ai-v0.3', 'v00.3.0', 'v0.3.0-',
        'v0.3.0-preview..1', 'v0.3.0-preview.01', 'v0.3.0+build', 'ai-v0.3.0/other', "v0.3.0`n")) {
        Assert-Rejected $tag 'Invalid release tag'
    }
    "## [AI-0.3.0](https://example.invalid/tag)`n`n  `n## [0.3.0](https://example.invalid/core)`nCore notes." |
        Set-Content -LiteralPath $changelog -Encoding utf8
    Assert-Rejected 'ai-v0.3.0' 'Empty changelog entry for AI-0.3.0'
    '## 0.3.0' | Set-Content -LiteralPath $changelog -Encoding utf8
    Assert-Rejected 'v0.3.0' 'Empty changelog entry for 0.3.0'
    "## AI-0.3.0`nFirst.`n## [AI-0.3.0](https://example.invalid/tag)`nSecond." |
        Set-Content -LiteralPath $changelog -Encoding utf8
    Assert-Rejected 'ai-v0.3.0' 'Duplicate changelog entries for AI-0.3.0'
    "## [0.3.0](https://example.invalid/tag)`nFirst.`n## 0.3.0`nSecond." |
        Set-Content -LiteralPath $changelog -Encoding utf8
    Assert-Rejected 'v0.3.0' 'Duplicate changelog entries for 0.3.0'
    Write-Host "Release notes validation passed ($checks cases)."
} finally {
    foreach ($file in @($changelog, $metadata)) {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    Remove-Item -LiteralPath $directory
}
