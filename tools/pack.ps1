# Baut Setup und Update-Paket nach Releases/. Läuft auf GitHub und auf dem eigenen PC.
param(
    [string]$Previous, # Repo mit den bisherigen Versionen, damit Updates klein bleiben
    [string]$Version   # etwa 0.15.0-preview.1, sonst gilt Directory.Build.props
)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot)
function Assert-Exit($what) { if ($LASTEXITCODE -ne 0) { throw "$what ist fehlgeschlagen." } }

if (-not $Version) { $Version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version }
$isPreview = $Version.Contains('-')
$velopack = ([xml](Get-Content src/Andromedock.App/Andromedock.App.csproj)).SelectSingleNode("//PackageReference[@Include='Velopack']").Version
dotnet tool update --global vpk --version $velopack; Assert-Exit 'vpk'
Remove-Item publish, Releases -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish src/Andromedock.App -c Release -r win-x64 --self-contained -o publish -p:Version=$Version; Assert-Exit 'Publish'
# Der Name mit Nummer gilt für App, Verknüpfungen, Setup und beide Exe-Dateien. Beim Update zieht Velopack die Verknüpfungen um.
$name = "Andromedock $Version"
Rename-Item publish/Andromedock.exe "$name.exe"
Copy-Item LICENSE.txt, THIRD-PARTY-NOTICES.txt publish
Copy-Item licenses publish -Recurse
# Die Hinweise von .NET aus genau der Version, die gerade eingepackt wurde.
$net = (Get-Content publish/Andromedock.runtimeconfig.json -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { "$HOME/.nuget/packages" }
foreach ($part in @(@('Microsoft.NETCore.App', 'dotnet'), @('Microsoft.WindowsDesktop.App', 'dotnet-desktop'))) {
    $from = "$packages/$($part[0].ToLower()).runtime.win-x64/$(($net | Where-Object name -eq $part[0]).version)"
    Get-ChildItem $from -File | Where-Object Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\.txt)?$' |
        ForEach-Object { Copy-Item $_.FullName "publish/licenses/$($part[1])-$($_.BaseName.ToUpper()).txt" }
}

if ($Previous) {
    $older = @('download', 'github', '--repoUrl', $Previous)
    if ($isPreview) { $older += '--pre' }
    vpk @older
    if ($LASTEXITCODE -ne 0) { Write-Host 'Noch keine frühere Version vorhanden.' }
}
New-Item build -ItemType Directory -Force | Out-Null
(Get-Content NEUIGKEITEN.md -Raw).Replace('{NAME}', $name) | Set-Content build/neuigkeiten.md
# Eigene Kennung statt "Andromedock": Der gleichnamige Ordner in LocalAppData gehört Android und den Spielständen
# und würde sonst bei einer Deinstallation gelöscht.
vpk pack --packId itmkoeln.Andromedock --packVersion $Version --packDir publish --runtime win-x64 --mainExe "$name.exe" `
    --packTitle $name --packAuthors 'Thomas Müller' --icon src/Andromedock.App/Assets/andromedock.ico `
    --releaseNotes build/neuigkeiten.md
Assert-Exit 'vpk pack'

# Der Installer, den die Nutzer sehen. Er enthält das Setup von Velopack.
$iscc = Get-Item "${env:ProgramFiles(x86)}\Inno Setup *\ISCC.exe", "$env:ProgramFiles\Inno Setup *\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup *\ISCC.exe" -ErrorAction SilentlyContinue |
    Sort-Object { [int]($_.Directory.Name -replace '\D') } | Select-Object -Last 1
if (-not $iscc) { throw 'Inno Setup fehlt. Installiere es mit: winget install JRSoftware.InnoSetup' }
Remove-Item build/installer -Recurse -Force -ErrorAction SilentlyContinue
& $iscc.FullName /Qp "/DAppVersion=$Version" "/DNumber=$($Version.Split('-')[0])" "/DVelopackSetup=$PWD\Releases\itmkoeln.Andromedock-win-Setup.exe" installer/andromedock.iss
Assert-Exit 'Inno Setup'
Get-Item "build/installer/$name.exe" | Format-Table Name, Length
Get-ChildItem Releases | Format-Table Name, Length
