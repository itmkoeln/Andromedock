# Prüft next-version.ps1 mit erfundenen Markierungen.
$ErrorActionPreference = 'Stop'
$v = ([xml](Get-Content "$(Split-Path $PSScriptRoot)/Directory.Build.props")).Project.PropertyGroup.Version
function Test-Next($channel, $existing, $expected, $hours = 25, [switch]$Emergency) {
    try { $found = & "$PSScriptRoot/next-version.ps1" -Channel $channel -Existing $existing -PreviewPublished ([datetimeoffset]::UtcNow.AddHours(-$hours)) -Emergency:$Emergency } catch { $found = 'Fehler' }
    if ($found -ne $expected) { throw "$channel mit '$($existing -join ' ')': $found statt $expected" }
}
Test-Next Vorschau @('v0.1.0') "v$v-preview.1"
Test-Next Vorschau @('v0.1.0', "v$v-preview.1", "v$v-preview.10", "v$v-preview.9") "v$v-preview.11"
Test-Next Stabil @('v0.1.0', "v$v-preview.1") "v$v"
Test-Next Stabil @('v0.1.0') 'Fehler'
Test-Next Vorschau @("v$v") 'Fehler'
Test-Next Vorschau @('v99.0.0') 'Fehler'
Test-Next Stabil @("v$v-preview.1") 'Fehler' 23
Test-Next Stabil @("v$v-preview.1") "v$v" 1 -Emergency
Test-Next Stabil @('v0.1.0') 'Fehler' 1 -Emergency # auch im Notfall nie ganz ohne Vorschau
'Nummernvergabe in Ordnung.'
