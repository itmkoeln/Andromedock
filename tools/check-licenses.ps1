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
$velopack = ($assets.libraries.Keys | Where-Object { $_ -like 'Velopack/*' }).Split('/')[1]
if (-not (Get-Content "$Folder/licenses/velopack-rust.txt" -TotalCount 1).StartsWith("Velopack ${velopack}:")) {
    throw "licenses/velopack-rust.txt passt nicht zu Velopack $velopack. Neu erzeugen mit tools/velopack-licenses.py."
}
foreach ($file in 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt', 'licenses/dotnet-LICENSE.txt', 'licenses/dotnet-THIRD-PARTY-NOTICES.txt', 'licenses/dotnet-desktop-LICENSE.txt') {
    if (-not (Test-Path "$Folder/$file") -or (Get-Item "$Folder/$file").Length -lt 1000) { throw "$file fehlt im Paket." }
}
# Dateien, die weder von uns noch aus .NET oder einem genannten Paket stammen, hätten sonst niemand bemerkt.
$known = '^(Andromedock|System\.|Microsoft\.|Presentation|Windows|WinRT\.Runtime|UIAutomation|clr|coreclr|mscor|msquic|host|createdump|netstandard|Accessibility|DirectWriteForwarder|D3DCompiler_47_cor3|PenImc_cor3|ReachFramework|vcruntime140_cor3|wpfgfx_cor3|SharpGen\.|Vortice\.|Velopack)'
$strange = Get-ChildItem $Folder -Recurse -File -Include *.dll, *.exe | Where-Object Name -notmatch $known
if ($strange) { throw "Unbekannte Herkunft: $($strange.Name -join ', ')" }
if ($missing) { throw "Nicht in THIRD-PARTY-NOTICES.txt: $($missing -join ', ')" }
'Lizenzen in Ordnung.'
