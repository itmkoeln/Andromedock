<img src="src/Andromedock.App/Assets/logo.png" width="128" alt="Andromedock-Logo">

# Andromedock

Android-Apps unter Windows öffnen. Portierung von [ApkStart](https://github.com/RoutineMiku/apkstart) auf C#, .NET 10 und WPF.

**Stand 0.5:** Spiele laufen in einem aufgeräumten Fenster, F11 schaltet auf Vollbild. Gespielte Apps stehen in einer Bibliothek und lassen sich per Desktop-Verknüpfung starten. Andromedock liest Android-Pakete, installiert sie, startet sie im Android-Emulator und misst die Bildrate.

## Starten

`Andromedock.slnx` in Visual Studio 2026 öffnen (Workload „.NET-Desktopentwicklung“), `Andromedock.App` als Startprojekt festlegen, F5.

```
dotnet run --project src/Andromedock.App
dotnet run --project tests/Andromedock.Tests
dotnet run --project tests/Andromedock.Tests -- C:\Pfad\app.apk
```

Der letzte Befehl zeigt, was Andromedock in einer echten App erkennt.

## Android einrichten

`tools/setup.ps1` richtet .NET 10, Java, adb, den Emulator und die Android-Versionen ein. `-Nur14` oder `-Nur16` lädt nur eine Version. Reine ARM-Spiele brauchen Android 14. Fehlt die Windows-Hypervisor-Plattform (WHPX), aktiviert das Skript sie nach einer Administratorabfrage. Danach ist ein Neustart nötig.

## Spiele aus dem Play Store

Manche Spiele laden Zusatzdaten oder prüfen ihre Lizenz über den Play Store. Als Datei installiert melden sie dann zum Beispiel „Download failed because you may not have purchased this app“. „Im Play Store öffnen“ installiert sie stattdessen über das eigene Google-Konto.

## Android-Versionen

| Version | Rolle | RAM für Android |
|---|---|---|
| Android 16 (API 36) | Standard | ab 2 GB |
| Android 14 (API 34) | Rückfalloption, vor allem für reine ARM-Apps | ab 2 GB |
| Android 17 (API 37) | Experimentell, ab 16 GB RAM im PC | ab 4 GB |

Die Auflösung lässt sich in der App auf 1440p oder 4K stellen. Android rendert dann direkt in dieser Auflösung. Supersampling rendert zusätzlich 1,5- oder 2-mal so groß je Seite, höchstens in 8K. Die Bildrate folgt auf Wunsch dem Hauptmonitor, bis 240 Hz.

Die Werte stehen in `src/Andromedock.Core/Runtime/AndroidProfile.cs`.

## Grundsatz: herstellerneutral

Andromedock läuft mit Prozessoren von Intel und AMD und mit Grafikkarten von Intel, AMD und Nvidia. Es verwendet nur offene oder in Windows eingebaute Schnittstellen, keine Funktionen eines einzelnen Herstellers wie DLSS oder NVAPI.

## Aufbau

- `src/Andromedock.Core`: APK-Analyse, Profile, Kompatibilität, Steuerung des Emulators. Ohne Windows-Abhängigkeit.
- `src/Andromedock.App`: WPF-Oberfläche.
- `tests/Andromedock.Tests`: Tests ohne Zusatzpakete.

## Nächste Schritte

1. Spielstände sichern
2. Tastenbelegung und Gamepad, Android 11, Updates

## Lizenz

Der Lizenzhinweis von ApkStart (MIT) steht in `THIRD-PARTY-NOTICES.txt`. Eine Lizenz für Andromedock selbst ist noch nicht festgelegt.
