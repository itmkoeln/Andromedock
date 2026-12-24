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
    $all = Get-Process Andromedock* -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Id) '$($_.MainWindowTitle)' seit $($_.StartTime)" }
    $crash = Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime'; StartTime = (Get-Date).AddMinutes(-5) } -MaxEvents 1 -ErrorAction SilentlyContinue
    throw "$id ist nicht erschienen. Prozess $($process.Id) beendet: $($process.HasExited). Vorhanden: $($all -join ', '). $($crash.Message)"
}
# Auf dem englischen Windows von GitHub muss die Oberfläche englisch sein, ohne deutsche Reste.
function Assert-English($where) {
    $automation = [System.Windows.Automation.AutomationElement]
    $isOurs = [System.Windows.Automation.PropertyCondition]::new($automation::ProcessIdProperty, $process.Id)
    $names = foreach ($window in $automation::RootElement.FindAll('Children', $isOurs)) {
        foreach ($element in $window.FindAll('Subtree', [System.Windows.Automation.Condition]::TrueCondition)) { $element.Current.Name; $element.Current.HelpText }
    }
    $names = $names | Where-Object { $_ } | Sort-Object -Unique
    "$where`: $($names.Count) Texte: $(($names | ForEach-Object { $_.Substring(0, [Math]::Min(60, $_.Length)) }) -join ' | ')"
    $german = $names | Where-Object { $_ -ne 'Beispiel' -and $_ -cmatch '[äöüßÄÖÜ„]|\b(ist|nicht|wird|und|oder|der|die|das|kein|mit|von|noch|auf|Spiel|Abbrechen|beenden|starten|Aus|An|Fertig)\b' }
    $german = @($german | Where-Object { $_ -notmatch 'Thomas Müller' }) # ein Name wird nicht übersetzt
    if ($german) { throw "Deutsche Reste auf $where`: $($german -join ' | ')" }
}
function Get-Choice($id) {
    (Wait-Element $id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
}
function Select-Choice($id) { (Get-Choice $id).Select() }
function Push-Button($id) {
    (Wait-Element $id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

$setup = Get-Item build/installer/Andromedock*.exe
$brand = $setup.BaseName # etwa "Andromedock 0.28.0-preview.0"
if ($brand -notmatch '^Andromedock \d+\.\d+\.\d+-preview\.0$') { throw "Falscher Name des Installers: $brand" }
$exe = "$app\current\$brand.exe"
$about = $setup.VersionInfo
if ($about.LegalCopyright.Trim() -ne 'Copyright © 2026 Thomas Müller' -or $about.CompanyName.Trim() -ne 'Thomas Müller') { throw "Falsche Angaben im Installer: $($about.LegalCopyright), $($about.CompanyName)" }

# Den Installer einmal zeigen und wieder schließen.
$shown = Start-Process $setup -PassThru
Start-Sleep 8
Save-Screen installer
Get-Process Andromedock* | Stop-Process -Force
$shown.WaitForExit()

function Install($tasks) {
    $run = Start-Process $setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/MERGETASKS=`"$tasks`"", "/LOG=`"$PWD\Releases\installer.log`"" -PassThru -Wait
    if ($run.ExitCode -ne 0 -or -not (Test-Path $exe)) {
        Get-Content Releases/installer.log -Tail 25
        throw "Die App wurde nicht installiert, der Installer endete mit $($run.ExitCode)."
    }
}
# Erst ohne Verknüpfung auf dem Desktop, dann noch einmal darüber mit.
$desktop = "$([Environment]::GetFolderPath('Desktop'))\$brand.lnk"
Install '!desktop'
if (Test-Path $desktop) { throw 'Die Verknüpfung auf dem Desktop entstand trotz Abwahl.' }
Install 'desktop'
if (-not (Test-Path $desktop)) { throw 'Die Verknüpfung auf dem Desktop fehlt.' }
$links = Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu\Programs" -Recurse -Filter 'Andromedock*.lnk'
if ($links.Name -ne "$brand.lnk") { throw "Im Startmenü steht: $($links.Name -join ', ')" }

# Überall unser Symbol und genau ein Eintrag unter "Installierte Apps".
function Get-Look($file) {
    $image = [System.Drawing.Icon]::ExtractAssociatedIcon($file).ToBitmap()
    -join (0..31 | ForEach-Object { $image.GetPixel($_, 16).ToArgb().ToString('x8') })
}
$wanted = [System.Drawing.Icon]::new("$PWD\src\Andromedock.App\Assets\andromedock.ico", 32, 32).ToBitmap()
$wanted = -join (0..31 | ForEach-Object { $wanted.GetPixel($_, 16).ToArgb().ToString('x8') })
$entries = @(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like 'Andromedock*' })
if ($entries.DisplayName -ne $brand) { throw "Unter Installierte Apps steht: $($entries.DisplayName -join ', ')" }
if ($entries.Count -ne 1) { throw "Einträge unter Installierte Apps: $($entries.Count)" }
$shell = New-Object -ComObject WScript.Shell
$places = [ordered]@{ Installer = $setup.FullName; Programm = $exe; 'Installierte Apps' = $entries[0].DisplayIcon.Trim('"') }
foreach ($link in @($desktop) + @($links.FullName)) {
    $icon = $shell.CreateShortcut($link).IconLocation -replace ',-?\d+$'
    $places[$link] = if ($icon) { $icon } else { $shell.CreateShortcut($link).TargetPath }
}
foreach ($place in $places.Keys) { if ((Get-Look $places[$place]) -ne $wanted) { throw "Falsches Symbol: $place ($($places[$place]))" } }
"Installer in Ordnung. Eintrag: $($entries[0].DisplayName), $($entries[0].Publisher). Symbol geprüft: $($places.Keys -join ', ')"

Get-Process Andromedock* -ErrorAction SilentlyContinue | Stop-Process -Force
$process = Start-Process $exe -PassThru
Start-Sleep 15
$process.Refresh()
if ($process.HasExited) { throw "Die App hat sich beim Start beendet (Code $($process.ExitCode))." }
if ($process.MainWindowHandle -eq 0) { throw 'Die App zeigt kein Fenster.' }
if ($process.MainWindowTitle -ne $brand) { throw "Das Fenster heißt $($process.MainWindowTitle)." }
Assert-English Startseite
Save-Screen start

# Sprache umschalten: Die App startet dabei neu. Danach zurück, damit der Rest auf Englisch weitergeht.
foreach ($step in @(@('GermanLanguage', 'Ohne Anleitung weiter'), @('EnglishLanguage', 'Continue without guide'))) {
    $old = $process
    Push-Button 'HelpButton'
    (Wait-Element $step[0]).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    if (-not $old.WaitForExit(15000)) { throw 'Die App startet beim Sprachwechsel nicht neu.' }
    foreach ($i in 1..30) { $process = Get-Process Andromedock* -ErrorAction SilentlyContinue | Where-Object Id -ne $old.Id | Select-Object -First 1; if ($process) { break }; Start-Sleep 1 }
    $label = (Wait-Element 'GuideSkipButton').Current.Name
    if ($label -ne $step[1]) { throw "Nach dem Sprachwechsel heißt der Knopf '$label' statt '$($step[1])'." }
}
'Sprachwechsel in Ordnung.'

# Der geführte Start erkennt, was diesem PC noch fehlt. Übersprungen kommt er nicht wieder.
foreach ($step in 'GuidePcText', 'GuideHypervisorText', 'GuideAndroidText') { "Anleitung: $((Wait-Element $step).Current.Name)" }
Push-Button 'GuideSkipButton'
if ((Wait-Element 'StartButton').Current.Name -ne 'Choose app') { throw 'Nach dem Überspringen fehlt die Startseite.' }
if (-not (Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).GuideDone) { throw 'Das Überspringen wurde nicht gemerkt.' }
'Geführter Start in Ordnung.'

# Beispiel-App öffnen und bis zur Lizenz von Google durchklicken. Zugestimmt wird hier nicht.
dotnet run --project tests/Andromedock.Tests -c Release --no-build -- --write-sample "$PWD\Releases\beispiel.apk"
Start-Process $exe "`"$PWD\Releases\beispiel.apk`""
Start-Sleep 5
Assert-English Spielseite
Push-Button 'PlayButton'
Push-Button 'SetupButton'
Wait-Element 'LicenseText' | Out-Null
Assert-English Lizenz
Save-Screen lizenz
$process | Stop-Process -Force
$process.WaitForExit()

# Fenster für Updates und Hilfe, von dort zum Melden. Gemeldet wird nichts.
$process = Start-Process $exe -PassThru
Push-Button 'HelpButton'
Wait-Element 'CheckButton' | Out-Null
Assert-English Hilfe
Push-Button 'CheckButton'
Start-Sleep 5
"Suche: $((Wait-Element 'CheckText').Current.Name)"
$ours = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
Save-Screen hilfe
Push-Button 'AboutButton'
"Über: $((Wait-Element 'VersionText').Current.Name), $((Wait-Element 'CopyrightText').Current.Name)"
Assert-English Über
Save-Screen ueber
Push-Button 'CloseButton'
Push-Button 'TestButton'
Wait-Element 'spielstand-Works' | Out-Null
Assert-English Testrunde
Save-Screen testrunde
Select-Choice 'spielstand-Works'
Start-Sleep 1
if ((Get-Content "$data\testrunde.json" -Raw | ConvertFrom-Json).Results.spielstand.Verdict -ne 'Works') { throw 'Die Antwort der Testrunde wurde nicht gespeichert.' }
Remove-Item "$data\testrunde.json"
# Beim Spielstart geht das Hauptfenster in die Taskleiste, die Testrunde muss stehen bleiben.
$main = [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)) | Where-Object { $_.Current.Name -eq $brand }
$main.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Minimized')
Start-Sleep 2
if ((Wait-Element 'spielstand-Works').Current.IsOffscreen) { throw 'Die Testrunde verschwindet mit dem Hauptfenster.' }
Save-Screen testrunde-allein
'Testrunde in Ordnung.'
$process | Stop-Process -Force
$process.WaitForExit()

# Zahnrad auf der Karte: Seite öffnen, ohne das Spiel zu starten.
dotnet run --project tests/Andromedock.Tests -c Release --no-build -- --write-library "$data\library"
$process = Start-Process $exe -PassThru
Push-Button 'SettingsButton'
Push-Button 'MoreButton'
Wait-Element 'SoundDirect' | Out-Null
Start-Sleep 2
Assert-English Bibliothek
$ours = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
$status = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'SetupButton')
foreach ($window in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $ours)) {
    if ($window.FindFirst('Descendants', $status)) { throw 'Das Zahnrad hat das Spiel gestartet.' }
}
Save-Screen bibliothek

# Einstellungen nur für dieses Spiel dürfen die gemeinsamen nicht ändern und müssen einen Neustart überstehen.
Select-Choice 'KioskOff'
Select-Choice 'ScopeOwn'
Select-Choice 'KioskOn'
Start-Sleep 1
$game = Get-Item "$data\games\*.json"
if (-not (Get-Content $game -Raw | ConvertFrom-Json).Options.Kiosk) { throw 'Kiosk wurde nicht für das Spiel gespeichert.' }
if ((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).Kiosk) { throw 'Kiosk gilt fälschlich für alle Spiele.' }
$process | Stop-Process -Force
$process.WaitForExit()
$process = Start-Process $exe -PassThru
Push-Button 'SettingsButton'
Start-Sleep 2 # Kiosk ist an, deshalb steht „Mehr“ von selbst offen
foreach ($id in 'ScopeOwn', 'KioskOn') { if (-not (Get-Choice $id).Current.IsSelected) { throw "$id ist nach dem Neustart nicht gewählt." } }

# Eine Belegung per Doppelklick: Windows kennt die Endung, Andromedock fragt nach und speichert.
Set-Content "$PWD\Releases\beispiel.andromap" '{"Format":"andromedock-belegung","Version":1,"Package":"de.beispiel.app","Game":"Beispiel","Bindings":[{"Input":"Key:49","X":0.5,"Y":0.5}]}'
Start-Process "$PWD\Releases\beispiel.andromap"
$auto = [System.Windows.Automation.AutomationElement]
$yes = [System.Windows.Automation.AndCondition]::new(
    [System.Windows.Automation.PropertyCondition]::new($auto::ClassNameProperty, 'Button'),
    [System.Windows.Automation.PropertyCondition]::new($auto::AutomationIdProperty, '6'))
$isOurs = [System.Windows.Automation.PropertyCondition]::new($auto::ProcessIdProperty, $process.Id)
$button = $null
foreach ($i in 1..30) {
    foreach ($window in $auto::RootElement.FindAll('Children', $isOurs)) { if (-not $button) { $button = $window.FindFirst('Descendants', $yes) } }
    if ($button) { break }
    Start-Sleep 1
}
Save-Screen frage
if (-not $button) { throw 'Andromedock fragt nach dem Doppelklick nicht nach.' }
Add-Type -Namespace Test -Name Native -MemberDefinition '[DllImport("user32.dll")] public static extern bool PostMessage(System.IntPtr window, uint message, System.IntPtr w, System.IntPtr l);'
[Test.Native]::PostMessage([IntPtr]$button.Current.NativeWindowHandle, 0x00F5, 0, 0) | Out-Null # klickt
Start-Sleep 1
if (-not (Get-Content "$data\controls\de.beispiel.app.json" -Raw).Contains('Key:49')) { throw 'Die Belegung wurde nicht übernommen.' }
Push-Button 'MappingsButton'
Wait-Element 'ListText' | Out-Null
Start-Sleep 3
Assert-English Belegungen
Save-Screen belegungen
$process | Stop-Process -Force
$process.WaitForExit()
$process = Start-Process $exe -PassThru
Push-Button 'SettingsButton'
Start-Sleep 2
Select-Choice 'ScopeAll'
Start-Sleep 1
if (-not (Get-Choice 'KioskOff').Current.IsSelected) { throw 'Die gemeinsamen Einstellungen gelten nicht wieder.' }
$text = (Wait-Element 'RenderSizeText').Current.Name
if ($text -notmatch 'GB') { throw "Arbeitsspeicher fehlt: $text" }
"Einstellungen je Spiel in Ordnung. $text"
$process | Stop-Process -Force
$process.WaitForExit()

# Mit einem Kinderprofil fragt Andromedock zuerst, wer spielt, und zeigt dem Kind nur seine Spiele.
Set-Content "$data\people.json" '{"All":[{"Id":"","Name":"Alex"},{"Id":"ab","Name":"Mia","IsChild":true,"MinutesPerDay":60}],"Pin":"AAAA:AAAA"}'
$process = Start-Process $exe -PassThru
$rows = Wait-Element 'Rows'
Save-Screen personen
Assert-English Personen
$isButton = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ClassNameProperty, 'Button')
$choose = @($rows.FindAll('Descendants', $isButton) | Where-Object { $_.Current.Name -eq 'Select' -and -not $_.Current.IsOffscreen })
if ($choose.Count -ne 2) { throw "Erwartet waren zwei Personen, zu sehen sind $($choose.Count)." }
$choose[1].GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
$name = (Wait-Element 'PersonText').Current.Name
Start-Sleep 2
Assert-English Kind
Save-Screen kind
$ours = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)
foreach ($id in 'StoreHomeButton', 'BackupsButton', 'HelpButton', 'OpenButton') {
    $hidden = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    foreach ($window in [System.Windows.Automation.AutomationElement]::RootElement.FindAll('Children', $ours)) {
        if ($window.FindFirst('Descendants', $hidden)) { throw "Ein Kind sieht $id." }
    }
}
if ($name -ne 'Mia') { throw "Falsche Person: $name" }
'Kinderprofil in Ordnung.'
$process | Stop-Process -Force
$process.WaitForExit()

# Zwei Fenster für zwei Personen, ein drittes mit derselben Person nicht.
Set-Content "$data\people.json" '{"All":[{"Id":"","Name":"Alex"},{"Id":"cd","Name":"Kim"}]}'
$settings = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
$settings | Add-Member Person '' -Force
Set-Content "$data\settings.json" ($settings | ConvertTo-Json)
$first = $process = Start-Process $exe -PassThru
if ((Wait-Element 'PersonText').Current.Name -ne 'Alex') { throw 'Das erste Fenster gehört der falschen Person.' }
$process = Start-Process $exe '--second cd' -PassThru
if ((Wait-Element 'PersonText').Current.Name -ne 'Kim') { throw 'Das zweite Fenster gehört der falschen Person.' }
Start-Sleep 2
if ($first.HasExited) { throw 'Das zweite Fenster hat das erste beendet.' }
$third = Start-Process $exe '--second cd' -PassThru
if (-not $third.WaitForExit(15000)) { throw 'Ein drittes Fenster ist aufgegangen.' }
if ((Get-Content "$data\settings.json" -Raw | ConvertFrom-Json).Person) { throw 'Das zweite Fenster hat die Person des ersten geändert.' }
$first, $process | Stop-Process -Force
$first.WaitForExit(); $process.WaitForExit()
'Zwei Fenster in Ordnung.'

# Wohnzimmer-Modus als Startansicht.
Remove-Item "$data\people.json"
$settings = Get-Content "$data\settings.json" -Raw | ConvertFrom-Json
$settings | Add-Member OpensRoom $true -Force
$settings | Add-Member Person '' -Force
Set-Content "$data\settings.json" ($settings | ConvertTo-Json)
$process = Start-Process $exe -PassThru
$hints = (Wait-Element 'Hints').Current.Name
Start-Sleep 1
Assert-English Wohnzimmer
Save-Screen wohnzimmer
if ($hints -notmatch 'Always start here: On') { throw "Falsche Hinweise: $hints" }
'Wohnzimmer als Startansicht in Ordnung.'
$process | Stop-Process -Force
$process.WaitForExit()

# Ein Update ändert den Namen der Exe. Alles, was auf sie zeigt, muss mitkommen, auch die Verknüpfung eines Spiels.
$next = $brand -replace '0$', '1'
Copy-Item publish build/next -Recurse
Rename-Item "build/next/$brand.exe" "$next.exe"
vpk pack --packId itmkoeln.Andromedock --packVersion $next.Split(' ')[1] --packDir build/next --runtime win-x64 --mainExe "$next.exe" `
    --packTitle $next --packAuthors 'Thomas Müller' --outputDir build/update --delta None --noPortable
if ($LASTEXITCODE -ne 0) { throw 'Das Update zum Testen ließ sich nicht bauen.' }
$game = $shell.CreateShortcut("$([Environment]::GetFolderPath('Desktop'))\Beispielspiel.lnk")
$game.TargetPath = $exe
$game.Arguments = '--play beispiel.spiel'
$game.Save()
Start-Process "$app\Update.exe" 'apply', '--silent', '--norestart', '--package', "`"$((Get-Item build/update/*-full.nupkg).FullName)`"" -Wait
$old, $exe = $exe, "$app\current\$next.exe"
if ((Test-Path $old) -or -not (Test-Path $exe)) { throw "Nach dem Update liegen dort: $((Get-ChildItem "$app\current\*.exe").Name -join ', ')" }
$desktop = $desktop.Replace($brand, $next)
foreach ($link in $desktop, "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\$next.lnk", $game.FullName) {
    if (-not (Test-Path $link)) { throw "Nach dem Update fehlt $link." }
    if ($shell.CreateShortcut($link).TargetPath -ne $exe) { throw "$link zeigt auf $($shell.CreateShortcut($link).TargetPath)." }
}
if ($shell.CreateShortcut($game.FullName).Arguments -ne '--play beispiel.spiel') { throw 'Die Verknüpfung des Spiels hat ihr Spiel verloren.' }
if (Test-Path $desktop.Replace($next, $brand)) { throw 'Die alte Verknüpfung liegt noch auf dem Desktop.' }
$entries = @(Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object { $_.PSObject.Properties['DisplayName'] -and $_.DisplayName -like 'Andromedock*' })
if ($entries.Count -ne 1 -or $entries[0].DisplayName -ne $next) { throw "Nach dem Update steht unter Installierte Apps: $($entries.DisplayName -join ', ')" }
$process = Start-Process $exe -PassThru
Wait-Element 'Hints' | Out-Null
Start-Sleep 2
$command = (Get-Item 'HKCU:\Software\Classes\Andromedock.Belegung\shell\open\command').GetValue('')
if (-not $command.Contains($exe)) { throw "Die Dateiendung startet noch $command." }
$starters = (Get-ChildItem "$app\Andromedock*.exe").Name
if ($starters -and $starters -ne "$next.exe") { throw "Alte Starter liegen noch da: $($starters -join ', ')" }
$process | Stop-Process -Force
$process.WaitForExit()
"Update mit neuem Namen in Ordnung: $brand wurde $next."

# Android und Spielstände müssen eine Deinstallation überstehen.
New-Item "$data\avd" -ItemType Directory -Force | Out-Null
Set-Content "$data\avd\spielstand.txt" 'bleibt'
Start-Process "$app\Update.exe" '--uninstall', '--silent' -Wait
Start-Sleep 5
if (Test-Path 'HKCU:\Software\Classes\.andromap') { throw 'Die Dateiendung ist nach der Deinstallation noch eingetragen.' }
if (Test-Path $desktop) { throw 'Die Verknüpfung auf dem Desktop ist nach der Deinstallation noch da.' }
if (Test-Path $exe) { throw 'Die App ist nach der Deinstallation noch da.' }
if (-not (Test-Path "$data\avd\spielstand.txt")) { throw 'Die Deinstallation hat Spielstände gelöscht.' }
'Setup in Ordnung.'
