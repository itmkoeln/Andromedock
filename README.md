<img src="src/Andromedock.App/Assets/logo.png" width="128" alt="Andromedock-Logo">

# Andromedock

Android-Apps unter Windows öffnen. Portierung von [ApkStart](https://github.com/RoutineMiku/apkstart) auf C#, .NET 10 und WPF.

Andromedock liest Android-Pakete, richtet Android ein, startet Spiele in einem aufgeräumten Fenster und misst die Bildrate.

## Installieren

`itmkoeln.Andromedock-win-Setup.exe` aus [Andromedock-Releases](https://github.com/itmkoeln/Andromedock-Releases/releases) ausführen. Beim ersten Spielstart bietet Andromedock an, Android einzurichten. Fehlt die Windows-Hypervisor-Plattform (WHPX), aktiviert die App sie auf Knopfdruck.

Android und Spielstände liegen in `%LocalAppData%\Andromedock`. Der Ordner bleibt bei einer Deinstallation erhalten.

## Bedienen

Im Spiel erscheint die Bedienleiste, wenn du mit der Maus oben in die Mitte fährst: Zurück, Android-Startbildschirm, Spiel schließen, Kiosk, Minimieren, Vollbild (F11) und Beenden.

- **Spiel schließen** beendet nur das Spiel. Android läuft weiter.
- **Kiosk** heftet das Spiel an. Android sperrt dann Home, Benachrichtigungen und andere Apps. Wischt man in Android 14 oder 16 von unten hinaus, holt Andromedock das Spiel nach etwa einer Sekunde zurück.
  Im Kiosk-Modus fragen „Spiel schließen“ und das X in der Leiste nach.
- **Android 11** ist für alte Spiele da. Es führt auch 32-Bit-Code aus und nimmt Apps jeden Alters an. Sicherheitsupdates gibt es dafür nicht mehr, für alles andere passt Android 14 oder 16 besser.
- **Tasten und Gamepad belegen** (Symbol in der Leiste): Stelle im Spiel anklicken, dann Taste oder Knopf drücken. Gespeichert wird das je Spiel. Beim Gamepad bewegt der linke Stick den Zeiger, A tippt, B ist Zurück, Menü zeigt die Leiste. Unterstützt werden Xbox-Gamepads und alles, was sich in Windows so meldet, dazu DualShock 4 und DualSense per USB oder Bluetooth.
- **Hochskalieren** rechnet das Bild im Vollbild mit FSR 1 hoch. Mit 1080p oder 1440p auf einem 4K-Monitor spart das viel Leistung. Es läuft auf jeder Grafikkarte mit Direct3D 11.
- **Sicherungen** kopiert das ganze Android einer Version mit allen Spielen und Spielständen, auf Knopfdruck und einmal pro Woche nach dem Beenden. Die neuesten drei bleiben erhalten. Der Ort lässt sich ändern, etwa auf ein anderes Laufwerk. Die Google-Anmeldung steckt mit darin, eine Sicherung gehört deshalb nicht in fremde Hände.
- **Updates und Hilfe** (Fragezeichen oben rechts): Update-Weg Stabil oder Vorschau, Fehler melden. Vor dem Melden siehst du den ganzen Text, abgeschickt wird erst bei GitHub.
- **Play Store** und **Android-Desktop** lassen sich von der Startseite aus ohne Spiel öffnen. Was du dort installierst, erscheint von selbst in der Bibliothek, Deinstalliertes verschwindet wieder.

## Entwickeln

`Andromedock.slnx` in Visual Studio 2026 öffnen (Workload „.NET-Desktopentwicklung“), `Andromedock.App` als Startprojekt festlegen, F5.

```
dotnet run --project tests/Andromedock.Tests
dotnet run --project tests/Andromedock.Tests -- C:\Pfad\app.apk
dotnet run --project tests/Andromedock.Tests -- --check-google
```

Der zweite Befehl zeigt, was Andromedock in einer App erkennt, der dritte prüft Googles Paketlisten.

## Texte und Sprachen

Im Code steht immer der deutsche Text: `T("Fertig")`, mit Werten `F($"{name} läuft")`, in XAML `{t:T 'Fertig'}`. Die englische Fassung kommt nach `src/Andromedock.Core/Language/English.cs`. Fehlt sie, schlägt der Test fehl.

## Neue Version veröffentlichen

1. Versionsnummer in `Directory.Build.props` erhöhen und `NEUIGKEITEN.md` anpassen. Der Text erscheint öffentlich beim Release.
2. Den Stand markieren. `v0.15.0-preview.1` geht nur an Nutzer der Vorschau, `v0.15.0` an alle. Erst wenn eine Vorschau mit echten Spielen getestet ist, bekommt derselbe Stand die Markierung ohne `-preview`.
3. GitHub baut, testet und legt Setup und Update in `Andromedock-Releases` ab. Dafür braucht dieses Repo das Secret `RELEASES_TOKEN`.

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

1. Setup signieren

## Lizenz

MIT, siehe `LICENSE.txt`. Der Lizenzhinweis von ApkStart steht in `THIRD-PARTY-NOTICES.txt`.
