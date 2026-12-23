# Installiert das gebaute Setup, startet die App und entfernt sie wieder. Nur für GitHub gedacht, nicht für den eigenen PC.
$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'Dieser Test deinstalliert Andromedock und läuft deshalb nur auf GitHub.' }
Set-Location (Split-Path $PSScriptRoot)
$app = "$env:LOCALAPPDATA\itmkoeln.Andromedock"
$data = "$env:LOCALAPPDATA\Andromedock"

Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes
function Save-Screen($name) {
    $area = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $image = [System.Drawing.Bitmap]::new($area.Width, $area.Height)
    [System.Drawing.Graphics]::FromImage($image).CopyFromScreen($area.Location, [System.Drawing.Point]::Empty, $area.Size)
    $image.Save("$PWD\Releases\$name.png")
}
function Wait-Element($id) {
    $automation = [System.Windows.Automation.AutomationElement]
    $isId = [System.Windows.Automation.PropertyCondition]::new($automation::AutomationIdProperty, $id)
    $isOurs = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $process.Id)
    foreach ($i in 1..60) {
        foreach ($window in $automation::RootElement.FindAll('Children', $isOurs)) {
            $found = $window.FindFirst('Descendants', $isId)
            if ($found) { return $found }
        }
        Start-Sleep 1
    }
    Save-Screen fehler
    throw "$id ist nicht erschienen."
}
function Push-Button($id) {
    (Wait-Element $id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

Start-Process (Get-Item Releases/*Setup.exe) '--silent' -Wait
if (-not (Test-Path "$app\current\Andromedock.exe")) { throw 'Die App wurde nicht installiert.' }
$links = Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter 'Andromedock*.lnk'
if (-not $links) { throw 'Der Startmenü-Eintrag fehlt.' }

Get-Process Andromedock -ErrorAction SilentlyContinue | Stop-Process -Force
$process = Start-Process "$app\current\Andromedock.exe" -PassThru
Start-Sleep 15
$process.Refresh()
if ($process.HasExited) { throw "Die App hat sich beim Start beendet (Code $($process.ExitCode))." }
if ($process.MainWindowHandle -eq 0) { throw 'Die App zeigt kein Fenster.' }
"Fenster: $($process.MainWindowTitle)"
Save-Screen start

# Beispiel-App öffnen und bis zur Lizenz von Google durchklicken. Zugestimmt wird hier nicht.
dotnet run --project tests/Andromedock.Tests -c Release --no-build -- --write-sample "$PWD\Releases\beispiel.apk"
Start-Process "$app\current\Andromedock.exe" "`"$PWD\Releases\beispiel.apk`""
Start-Sleep 5
Push-Button 'PlayButton'
Push-Button 'SetupButton'
Wait-Element 'LicenseText' | Out-Null
Save-Screen lizenz
$process | Stop-Process -Force
$process.WaitForExit()

# Android und Spielstände müssen eine Deinstallation überstehen.
New-Item "$data\avd" -ItemType Directory -Force | Out-Null
Set-Content "$data\avd\spielstand.txt" 'bleibt'
Start-Process "$app\Update.exe" '--uninstall', '--silent' -Wait
Start-Sleep 5
if (Test-Path "$app\current\Andromedock.exe") { throw 'Die App ist nach der Deinstallation noch da.' }
if (-not (Test-Path "$data\avd\spielstand.txt")) { throw 'Die Deinstallation hat Spielstände gelöscht.' }
'Setup in Ordnung.'
