# Nennt die Markierung für die nächste Veröffentlichung, etwa v0.16.0-preview.2 oder v0.16.0.
param(
    [Parameter(Mandatory)][ValidateSet('Vorschau', 'Stabil')][string]$Channel,
    [string]$Releases,
    [string[]]$Existing, # für Tests, sonst wird das Release-Repo gefragt
    [Nullable[datetimeoffset]]$PreviewPublished, # ebenso
    [switch]$Emergency # Stabil ohne Wartezeit
)
$ErrorActionPreference = 'Stop'
$version = ([xml](Get-Content "$(Split-Path $PSScriptRoot)/Directory.Build.props")).Project.PropertyGroup.Version
if ($null -eq $Existing) {
    $Existing = git ls-remote --tags --refs $Releases | ForEach-Object { ($_ -split 'refs/tags/')[1] }
    if ($LASTEXITCODE -ne 0) { throw 'Das Release-Repo ist nicht erreichbar.' }
}
if ($Existing -contains "v$version") {
    throw "Version $version ist schon für alle veröffentlicht. Erhöhe zuerst die Nummer in Directory.Build.props."
}
$newest = $Existing | Where-Object { $_ -match '^v(\d+\.\d+\.\d+)$' } | ForEach-Object { [version]$Matches[1] } | Sort-Object | Select-Object -Last 1
if ($newest -and [version]$version -lt $newest) { throw "Version $version ist älter als die veröffentlichte $newest." }

$pattern = "^v$([regex]::Escape($version))-preview\.(\d+)$"
$last = $Existing | Where-Object { $_ -match $pattern } | ForEach-Object { [int]$Matches[1] } | Sort-Object | Select-Object -Last 1
if ($Channel -eq 'Vorschau') { return "v$version-preview.$([int]$last + 1)" }
if ($null -eq $last) { throw "Version $version gab es noch nie als Vorschau. Veröffentliche sie zuerst als Vorschau und teste sie mit einem echten Spiel." }
$wait = [timespan]::FromHours(24)
if (-not $Emergency) {
    if (-not $PreviewPublished) {
        $repository = ([uri]$Releases).AbsolutePath.Trim('/')
        $headers = if ($env:TOKEN) { @{ Authorization = "Bearer $env:TOKEN" } } else { @{} }
        $PreviewPublished = [datetimeoffset](Invoke-RestMethod "https://api.github.com/repos/$repository/releases/tags/v$version-preview.$last" -Headers $headers).published_at
    }
    $left = $wait - ([datetimeoffset]::UtcNow - $PreviewPublished)
    if ($left -gt [timespan]::Zero) {
        throw "Die Vorschau $version ist noch keine 24 Stunden alt, es fehlen $([Math]::Ceiling($left.TotalHours)). Spiel sie so lange selbst. Bei einem dringenden Fehler hilft das Häkchen Notfall."
    }
}
"v$version"
