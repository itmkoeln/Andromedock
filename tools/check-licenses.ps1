# Nennt alles Fremde, das im Setup landet, samt Lizenz. Scheitert, wenn etwas davon nicht in THIRD-PARTY-NOTICES.txt steht.
param([string]$Folder = 'publish')
$ErrorActionPreference = 'Stop'
$notices = Get-Content "$(Split-Path $PSScriptRoot)/THIRD-PARTY-NOTICES.txt" -Raw
$assets = Get-Content "$(Split-Path $PSScriptRoot)/src/Andromedock.App/obj/project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$root = @($assets.packageFolders.Keys)[0]
$missing = @()
foreach ($name in $assets.libraries.Keys | Sort-Object) {
    $library = $assets.libraries[$name]
    if ($library.type -ne 'package') { continue }
    $id, $version = $name -split '/'
    $path = Join-Path $root $library.path
    $spec = ([xml](Get-Content (Get-ChildItem $path -Filter *.nuspec)[0].FullName)).package.metadata
    $license = if ($spec.license) { "$($spec.license.type): $($spec.license.InnerText)" } else { $spec.licenseUrl }
    $files = (Get-ChildItem $path | Where-Object Name -match 'licen|notice|copying').Name -join ', '
    "Paket: $id $version | $license | $($spec.copyright) | $($spec.projectUrl) | $files"
    if (-not $notices.Contains($id)) { $missing += $id }
}
"Dateien: $((Get-ChildItem $Folder -Recurse -File | ForEach-Object { $_.Name }) -join ' ')"
if ($missing) { throw "Nicht in THIRD-PARTY-NOTICES.txt: $($missing -join ', ')" }
'Lizenzen in Ordnung.'
