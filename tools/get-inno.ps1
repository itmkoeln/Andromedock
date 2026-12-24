# Stellt genau die Version von Inno Setup bereit, mit der wir testen. GitHub tauscht seine sonst ohne Ankündigung aus.
$ErrorActionPreference = 'Stop'
$wanted = 'WANTED'
function Get-Version {
    Get-Item "${env:ProgramFiles(x86)}\Inno Setup *\ISCC.exe", "$env:ProgramFiles\Inno Setup *\ISCC.exe" -ErrorAction SilentlyContinue | ForEach-Object { $_.VersionInfo.ProductVersion.Trim() }
}
"Vorhanden: $((Get-Version) -join ', ')"
if (@(Get-Version) -join ' ' -ne $wanted) {
    choco uninstall innosetup -y --no-progress | Out-Null
    # Chocolatey prüft den Download gegen die Prüfsumme, die zu dieser Version hinterlegt ist.
    choco install innosetup --version $wanted -y --no-progress --force --allow-downgrade
    if (@(Get-Version) -join ' ' -ne $wanted) { throw "Inno Setup $wanted fehlt, vorhanden: $((Get-Version) -join ', ')" }
}
exit 0
