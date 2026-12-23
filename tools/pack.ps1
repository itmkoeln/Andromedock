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
# Eigene Kennung statt "Andromedock": Der gleichnamige Ordner in LocalAppData gehört Android und den Spielständen
# und würde sonst bei einer Deinstallation gelöscht.
vpk pack --packId itmkoeln.Andromedock --packVersion $Version --packDir publish --runtime win-x64 --mainExe Andromedock.exe `
    --packTitle Andromedock --packAuthors 'Thomas Müller (itm)' --icon src/Andromedock.App/Assets/andromedock.ico `
    --releaseNotes NEUIGKEITEN.md
Assert-Exit 'vpk pack'
Get-ChildItem Releases | Format-Table Name, Length
