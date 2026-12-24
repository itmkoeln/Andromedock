# Stellt genau die Version von Inno Setup bereit, mit der wir testen. GitHub tauscht seine sonst ohne Ankündigung aus.
$ErrorActionPreference = 'Stop'
$wanted = 'WANTED'
function Get-Version {
    # ISCC.exe selbst nennt nur 0.0.0.0
    Get-ItemProperty 'HKLM:\Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup *', 'HKLM:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup *' -ErrorAction SilentlyContinue | ForEach-Object DisplayVersion
}
"Vorhanden: $((Get-Version) -join ', ')"
if (@(Get-Version) -join ' ' -ne $wanted) {
    choco uninstall innosetup -y --no-progress | Out-Null
    # Chocolatey prüft den Download gegen die Prüfsumme, die zu dieser Version hinterlegt ist.
    choco install innosetup --version $wanted -y --no-progress --force --allow-downgrade
    if (@(Get-Version) -join ' ' -ne $wanted) { throw "Inno Setup $wanted fehlt, vorhanden: $((Get-Version) -join ', ')" }
}
exit 0
