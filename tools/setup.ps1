<#
  Richtet alles ein, was Andromedock zum Bauen und Testen braucht.

  .\setup.ps1           alle drei Android-Versionen
  .\setup.ps1 -Nur14    nur Android 14 (für reine ARM-Spiele)
  .\setup.ps1 -Nur16    nur Android 16

  Bereits Vorhandenes wird übersprungen. Das Skript kann beliebig oft laufen.
#>
param(
    [switch]$Nur14,
    [switch]$Nur16
)

$ErrorActionPreference = 'Stop'
# Andromedock sucht genau hier.
$SdkPfad = Join-Path $env:LOCALAPPDATA 'Andromedock\sdk'
$AvdPfad = Join-Path $env:LOCALAPPDATA 'Andromedock\avd'
$versionen = if ($Nur14) { @(14) } elseif ($Nur16) { @(16) } else { @(14, 16, 17) }
$abbilder = @{
    14 = @{ Api = 34; Paket = 'system-images;android-34;google_apis_playstore;x86_64' }
    16 = @{ Api = 36; Paket = 'system-images;android-36;google_apis_playstore;x86_64' }
    17 = @{ Api = 37; Paket = 'system-images;android-37.0;google_apis_playstore_ps16k;x86_64' }
}
$repo = 'https://dl.google.com/android/repository/'

function Step($text) { Write-Host "`n== $text" -ForegroundColor Yellow }
function Test-Command($name) { [bool](Get-Command $name -ErrorAction SilentlyContinue) }
function Assert-Exit($what) { if ($LASTEXITCODE -ne 0) { throw "$what ist fehlgeschlagen (Code $LASTEXITCODE)." } }

function Get-Download($url, $target) {
    & curl.exe --fail --location --retry 3 --output $target $url
    Assert-Exit "Download von $url"
}

function Find-Java {
    $roots = @($env:JAVA_HOME) + @(Get-ChildItem "$env:ProgramFiles\Microsoft\jdk-*" -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | ForEach-Object FullName)
    foreach ($root in $roots) {
        if (-not $root -or -not (Test-Path "$root\release")) { continue }
        if ((Get-Content "$root\release" -Raw) -match 'JAVA_VERSION="(\d+)' -and [int]$Matches[1] -ge 17) { return $root }
    }
}

Step 'Speicherplatz'
$noetig = if ($versionen.Count -eq 1) { 15 } else { 35 }
New-Item -ItemType Directory -Force $SdkPfad | Out-Null
$frei = [math]::Floor((Get-Item $SdkPfad).PSDrive.Free / 1GB)
if ($frei -lt $noetig) { throw "Nur $frei GB frei, empfohlen sind $noetig GB. Mit -Nur14 oder -Nur16 geht es sparsamer." }
Write-Host "$frei GB frei"

Step '.NET 10 SDK'
$hat10 = (Test-Command dotnet) -and ((& dotnet --list-sdks) -match '^10\.')
if ($hat10) { Write-Host 'bereits vorhanden' }
else { & winget install --exact --id Microsoft.DotNet.SDK.10 --source winget; Assert-Exit '.NET 10' }

Step 'Java 21 (nur für Googles SDK-Manager)'
$java = Find-Java
if ($java) { Write-Host "bereits vorhanden: $java" }
else {
    & winget install --exact --id Microsoft.OpenJDK.21 --source winget; Assert-Exit 'Java 21'
    $java = Find-Java
    if (-not $java) { throw 'Java wurde installiert, aber nicht gefunden. Bitte PowerShell neu öffnen und das Skript erneut starten.' }
}
$env:JAVA_HOME = $java

Step 'Android-Kommandozeilenwerkzeuge'
$sdkmanager = Join-Path $SdkPfad 'cmdline-tools\latest\bin\sdkmanager.bat'
if (Test-Path $sdkmanager) { Write-Host 'bereits vorhanden' }
else {
    $temp = Join-Path $env:TEMP ('andromedock-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory $temp | Out-Null
    try {
        Get-Download ($repo + 'repository2-3.xml') "$temp\index.xml"
        $index = New-Object System.Xml.XmlDocument
        $index.Load("$temp\index.xml")
        $archive = $index.SelectSingleNode("//*[local-name()='remotePackage'][@path='cmdline-tools;latest']//*[local-name()='archive'][*[local-name()='host-os']='windows']/*[local-name()='complete']")
        if (-not $archive) { throw 'Googles Paketliste hat sich geändert, die Werkzeuge wurden nicht gefunden.' }
        $url = $archive.SelectSingleNode("*[local-name()='url']").InnerText
        $soll = $archive.SelectSingleNode("*[local-name()='checksum']").InnerText
        Get-Download ($repo + $url) "$temp\tools.zip"
        if ((Get-FileHash "$temp\tools.zip" -Algorithm SHA1).Hash -ne $soll) { throw 'Die Prüfsumme der Android-Werkzeuge stimmt nicht.' }
        Expand-Archive "$temp\tools.zip" "$temp\tools"
        New-Item -ItemType Directory -Force "$SdkPfad\cmdline-tools" | Out-Null
        Move-Item "$temp\tools\cmdline-tools" "$SdkPfad\cmdline-tools\latest"
    }
    finally { Remove-Item $temp -Recurse -Force -ErrorAction SilentlyContinue }
}

Step 'Googles Lizenzen (bitte selbst lesen und mit y bestätigen)'
& $sdkmanager "--sdk_root=$SdkPfad" --licenses
Assert-Exit 'Lizenzabfrage'

Step 'adb, Emulator und Android-Systemabbilder (mehrere GB)'
$pakete = @('platform-tools', 'emulator') + @($versionen | ForEach-Object { $abbilder[$_].Paket })
foreach ($paket in $pakete) {
    Write-Host "`n$paket"
    # Über eine Datei, weil Batchdateien Semikolons in Argumenten unterschiedlich behandeln.
    $liste = Join-Path $SdkPfad 'paket.txt'
    [IO.File]::WriteAllText($liste, $paket)
    try { & $sdkmanager "--sdk_root=$SdkPfad" "--package_file=$liste"; Assert-Exit $paket }
    finally { Remove-Item $liste -ErrorAction SilentlyContinue }
    if (-not (Test-Path (Join-Path $SdkPfad ($paket -replace ';', '\')))) { throw "$paket wurde nicht installiert." }
}

Step 'Virtuelle Geräte'
New-Item -ItemType Directory -Force $AvdPfad | Out-Null
$env:ANDROID_HOME = $SdkPfad
$env:ANDROID_SDK_ROOT = $SdkPfad
$env:ANDROID_AVD_HOME = $AvdPfad
foreach ($version in $versionen) {
    $name = "andromedock-$($abbilder[$version].Api)"
    if (Test-Path "$AvdPfad\$name.avd\config.ini") { Write-Host "$name bereits vorhanden"; continue }
    # "no" beantwortet die Frage nach einem eigenen Hardwareprofil.
    # Die inneren Anführungszeichen schützen die Semikolons vor der Batchdatei.
    'no' | & "$SdkPfad\cmdline-tools\latest\bin\avdmanager.bat" create avd --name $name --package ('"' + $abbilder[$version].Paket + '"')
    Assert-Exit $name
    if (-not (Test-Path "$AvdPfad\$name.avd\config.ini")) { throw "$name wurde nicht angelegt." }
}

$loesung = Join-Path (Split-Path $PSScriptRoot) 'Andromedock.slnx'
if (Test-Path $loesung) {
    Step 'Projektpakete'
    $dotnet = if (Test-Command dotnet) { 'dotnet' } else { "$env:ProgramFiles\dotnet\dotnet.exe" }
    & $dotnet restore $loesung
    Assert-Exit 'dotnet restore'
}

Step 'Hardwarebeschleunigung (WHPX)'
$neustart = $false
& "$SdkPfad\emulator\emulator.exe" -accel-check
if ($LASTEXITCODE -ne 0) {
    $hypervisor = (Get-CimInstance Win32_ComputerSystem).HypervisorPresent
    $firmware = (Get-CimInstance Win32_Processor | Select-Object -First 1).VirtualizationFirmwareEnabled
    if (-not $hypervisor -and -not $firmware) {
        throw 'Die Virtualisierung ist im BIOS/UEFI ausgeschaltet. Aktiviere dort Intel VT-x oder AMD SVM und starte das Skript erneut.'
    }
    Write-Host 'WHPX wird aktiviert. Windows fragt gleich nach Administratorrechten.'
    $skript = Join-Path $PSScriptRoot 'enable-whpx.ps1'
    try {
        $prozess = Start-Process powershell.exe -Verb RunAs -Wait -PassThru `
            -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$skript`""
    }
    catch { throw 'WHPX wurde nicht aktiviert, weil die Administratorrechte fehlen. Starte das Skript erneut und bestätige die Abfrage.' }
    if ($prozess.ExitCode -notin 0, 3010) { throw "WHPX ließ sich nicht aktivieren (Code $($prozess.ExitCode))." }
    $neustart = $true
}

Write-Host "`nFertig. Android liegt in $SdkPfad" -ForegroundColor Green
if ($neustart) { Write-Host 'Bitte speichere deine Arbeit und starte den PC neu, damit WHPX aktiv wird.' -ForegroundColor Yellow }
