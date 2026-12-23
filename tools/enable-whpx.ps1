# Aktiviert die Windows-Hypervisor-Plattform (WHPX). Braucht Administratorrechte.
# Aufgerufen von setup.ps1 und von Andromedock selbst.
# Ergebnis: 0 = bereit, 3010 = Neustart noetig, alles andere = Fehler.
$ErrorActionPreference = 'Stop'
$system = Join-Path $env:SystemRoot 'System32'

& "$system\dism.exe" /online /enable-feature /featurename:HypervisorPlatform /all /norestart
$code = $LASTEXITCODE
if ($code -ne 0 -and $code -ne 3010) { exit $code }
$restart = $code -eq 3010

# Manche Tuning-Anleitungen schalten den Hypervisor im Startmenue-Eintrag ab. Dann hilft die Funktion allein nicht.
$boot = & "$system\bcdedit.exe" /enum '{current}' | Out-String
if ($boot -match '(?im)^hypervisorlaunchtype\s+(off|aus)') {
    & "$system\bcdedit.exe" /set '{current}' hypervisorlaunchtype auto
    if ($LASTEXITCODE -ne 0) { exit 1 }
    $restart = $true
}
if ($restart) { exit 3010 }
exit 0
