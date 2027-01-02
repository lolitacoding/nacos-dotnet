<#
.SYNOPSIS
    Validates a release tag and returns its exact changelog entry before publication.
.EXAMPLE
    ./tools/get-release-notes.ps1 -Tag ai-v0.3.0 -OutputPath ./artifacts/release-notes.json
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Tag,
    [string] $Changelog = (Join-Path $PSScriptRoot '../CHANGELOG.md'),
    [string] $OutputPath
)

$ErrorActionPreference = 'Stop'
# Build metadata is deliberately excluded: NuGet package versions and the verification script
# use the stable or prerelease identity, without a metadata suffix.
$number = '(?:0|[1-9][0-9]*)'
$identifier = '(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)'
$versionPattern = "$number\.$number\.$number(?:-$identifier(?:\.$identifier)*)?"
if ($Tag -cnotmatch "\A(?<ai>ai-)?v(?<version>$versionPattern)\z") {
    throw "Invalid release tag '$Tag'. Expected v<semver> or ai-v<semver>."
}
$version = $Matches.version
$aiOnly = $Matches.ai -ceq 'ai-'
$label = if ($aiOnly) { "AI-$version" } else { $version }
$lines = [IO.File]::ReadAllLines((Resolve-Path -LiteralPath $Changelog).Path)
$headings = [Collections.Generic.List[int]]::new()
$matchesForLabel = [Collections.Generic.List[int]]::new()
for ($index = 0; $index -lt $lines.Length; $index++) {
    if ($lines[$index] -cmatch '^##(?:[ \t]+|$)') {
        $headings.Add($index)
        if ($lines[$index] -cmatch '^##[ \t]+(?:\[(?<label>[^\]]+)\]|(?<label>\S+))' -and
            $Matches.label -ceq $label) {
            $matchesForLabel.Add($index)
        }
    }
}
if ($matchesForLabel.Count -eq 0) { throw "Missing changelog entry for $label" }
if ($matchesForLabel.Count -ne 1) { throw "Duplicate changelog entries for $label" }
$start = $matchesForLabel[0] + 1
$end = $lines.Length
foreach ($heading in $headings) {
    if ($heading -ge $start) { $end = $heading; break }
}
$notes = if ($end -gt $start) { ($lines[$start..($end - 1)] -join "`n").Trim() } else { '' }
if ([string]::IsNullOrWhiteSpace($notes)) { throw "Empty changelog entry for $label" }
$release = [pscustomobject][ordered]@{
    Tag = $Tag
    Version = $version
    AIOnly = $aiOnly
    Notes = $notes
}
if ($OutputPath) {
    $release | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $OutputPath -Encoding utf8
}
$release
