<img src="src/Andromedock.App/Assets/logo.png" width="128" alt="Andromedock-Logo">

# Andromedock

**English:** Andromedock runs Android games on Windows 11 in a window of their own, with game bar, key mapping, gamepads, FSR upscaling and backups. The app is available in English and German. Download it from [Andromedock-Releases](https://github.com/itmkoeln/Andromedock-Releases/releases), ask questions on [Discord](https://itm.ovh/discord-andromedock). See [privacy](#datenschutz--privacy) and [code signing](#signatur--code-signing).

Android-Apps unter Windows öffnen. Portierung von [ApkStart](https://github.com/RoutineMiku/apkstart) auf C#, .NET 10 und WPF.

Andromedock liest Android-Pakete, richtet Android ein, startet Spiele in einem aufgeräumten Fenster und misst die Bildrate.

## Installieren

`Andromedock <Version>.exe` aus [Andromedock-Releases](https://github.com/itmkoeln/Andromedock-Releases/releases) ausführen. Beim ersten Spielstart bietet Andromedock an, Android einzurichten. Fehlt die Windows-Hypervisor-Plattform (WHPX), aktiviert die App sie auf Knopfdruck.

Android und Spielstände liegen in `%LocalAppData%\Andromedock`. Der Ordner bleibt bei einer Deinstallation erhalten.

## Bedienen

Im Spiel erscheint die Bedienleiste, wenn du mit der Maus oben in die Mitte fährst: Zurück, Android-Startbildschirm, Spiel schließen, Kiosk, Minimieren, Vollbild (F11) und Beenden.

- **Spiel schließen** beendet nur das Spiel. Android läuft weiter.
- **Kiosk** heftet das Spiel an. Android sperrt dann Home, Benachrichtigungen und andere Apps. Wischt man in Android 14 oder 16 von unten hinaus, holt Andromedock das Spiel nach etwa einer Sekunde zurück.
  Im Kiosk-Modus fragen „Spiel schließen“ und das X in der Leiste nach.
- **Android 11** ist für alte Spiele da. Es führt auch 32-Bit-Code aus und nimmt Apps jeden Alters an. Sicherheitsupdates gibt es dafür nicht mehr, für alles andere passt Android 14 oder 16 besser.
- **Tasten und Gamepad belegen** (Symbol in der Leiste): Stelle im Spiel anklicken, dann Taste oder Knopf drücken. Gespeichert wird das je Spiel. Beim Gamepad bewegt der linke Stick den Zeiger, A tippt, B ist Zurück, Menü zeigt die Leiste. Unterstützt werden Xbox-Gamepads und alles, was sich in Windows so meldet, dazu DualShock 4 und DualSense per USB oder Bluetooth.
- **Hochskalieren** rechnet das Bild im Vollbild mit FSR 1 hoch. Mit 1080p oder 1440p auf einem 4K-Monitor spart das viel Leistung. Es läuft auf jeder Grafikkarte mit Direct3D 11.
- **Sicherungen** kopiert das ganze Android einer Version mit allen Spielen und Spielständen, auf Knopfdruck und einmal pro Woche nach dem Beenden. Die neuesten drei bleiben erhalten, dazu die letzten beiden Stände vor dem Zurückspielen. „Als Datei“ und „Aus Datei“ bringen eine Sicherung auf einen anderen PC (Testfunktion). Bei Android 16 übernimmt „Aus Android 14“ Anmeldung, Spiele und Spielstände von dort (Testfunktion). Der Ort lässt sich ändern, etwa auf ein anderes Laufwerk. Die Google-Anmeldung steckt mit darin, eine Sicherung gehört deshalb nicht in fremde Hände.
- **Steuerung** je Spiel: Halten, Einrasten, Schnellfeuer, Wischen, Makro (bis zu 12 Stellen nacheinander) und Stick (WASD, Pfeiltasten oder linker Stick am Gamepad).
- **Bildschirmfoto (F8), Aufnahme mit Spielton (F9)** und auf Wunsch die letzten 30 Sekunden nachträglich (F10). Bilder und Videos liegen in den Windows-Ordnern „Bilder“ und „Videos“ unter `Andromedock`.
- **Erfahrungen anderer** auf der Seite jedes Spiels: läuft es, mit welchem Android, woran hakt es. Eigene über „Erfahrung teilen“.
- **Tasten einblenden:** zeigt die Belegung halb durchsichtig im Spiel, an und aus über die Bedienleiste. Auf Aufnahmen ist sie nicht zu sehen.
- **Dateien austauschen:** ins Fenster ziehen, sie landen in den Downloads von Android. Bilder, Videos und Downloads lassen sich über „Dateien“ zurückholen.
- **Belegungen teilen** als `.andromap`-Datei oder über die Liste in der App.
- **Einstellungen je Spiel:** „Gilt für: Nur dieses Spiel“ merkt sich Auflösung, Bildrate, Ton, Hochskalieren, Kiosk, Arbeitsspeicher und Kerne für dieses Spiel.
- **Spielzeit** in der Bibliothek und als Übersicht der letzten sieben Tage, gezählt wird nur, solange das Spiel Bilder zeichnet.
- **Geführter erster Start:** prüft den PC, bereitet Windows vor, richtet Android ein und führt zum ersten Spiel. Nach einem Neustart geht es an derselben Stelle weiter.
- **Wohnzimmer-Modus** (Bildschirm-Symbol oben): große Bibliothek im Vollbild, ganz mit dem Gamepad bedienbar. Im Spiel öffnet der Menüknopf ein Pausenmenü. Auf Wunsch beginnt Andromedock immer dort.
- **Personen** (Testfunktion, Symbol oben): Jede hat ein eigenes Android mit eigenem Google-Konto, eigener Bibliothek und eigenen Spielständen. Kinder bleiben im Kiosk-Modus, sehen weder Play Store noch Einstellungen und haben auf Wunsch eine tägliche Spielzeit. Die PIN ist eine Hürde, kein Schloss.
- **Zwei Spiele gleichzeitig** (Testfunktion): Unter „Personen“ ein weiteres Profil in einem zweiten Fenster öffnen. Es hat sein eigenes Android, Spiele und Spielstände sind also getrennt. Empfohlen ab 16 GB Arbeitsspeicher.
- **Android verschieben** (Testfunktion)**:** Im Hilfefenster unter „Speicherplatz“ auf ein anderes Laufwerk mit NTFS. Am alten Ort bleiben Verknüpfungen (Junctions), so findet auch eine ältere Version alles wieder.
- Vor jedem Update sichert Andromedock deine Spielstände. Macht die neue Version Probleme, führt „Zurück zu …“ im Hilfefenster zur vorherigen.
- **Einstellungen und Hilfe** (Zahnrad oben rechts): Aussehen, Sprache, Testrunde mit einem echten Spiel, Update-Weg Stabil oder Vorschau, Fehler melden. Vor dem Melden siehst du den ganzen Text, abgeschickt wird erst bei GitHub.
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

## Installer

`installer/andromedock.iss` (Inno Setup) ist der Installer für die Nutzer. Er führt das darin enthaltene Setup von Velopack aus, das auch die Updates und die Deinstallation übernimmt. `tools/pack.ps1` baut beides, lokal braucht es dafür `winget install JRSoftware.InnoSetup`. Nach einer Änderung am Logo die Bilder mit `installer/make-images.py` neu zeichnen.

## Webseite

Der Ordner `docs` ist die Webseite. Jede Änderung auf `master` baut daraus das Image `ghcr.io/itmkoeln/andromedock-webseite`. Den Stack für Portainer enthält `webseite/compose.yml` (Port 4590). Die Texte beider Sprachen stehen in `tools/webseite.py`, nach einer Änderung `python tools/webseite.py` ausführen. Jeden Montag entsteht das Image neu, damit Sicherheitsupdates von nginx hineinkommen. Die Bilder zeichnet der Lauf „Bilder“ aus der echten Oberfläche: einen Zweig `bilder-…` pushen, sie landen dort in `docs/bilder`.

## Neue Version veröffentlichen

1. Versionsnummer in `Directory.Build.props` erhöhen, `NEUIGKEITEN.md` anpassen und mergen. Der Text erscheint öffentlich beim Release.
2. Unter [Actions → Veröffentlichen](https://github.com/itmkoeln/Andromedock/actions/workflows/release.yml) auf „Run workflow“ klicken und **Vorschau** wählen. Die Nummer vergibt der Lauf selbst.
3. Mit einem echten Spiel testen. Danach denselben Knopf mit **Stabil** drücken, dann bekommen es alle. Das geht frühestens 24 Stunden nach der Vorschau. Für dringende Korrekturen gibt es das Häkchen „Notfall“.

**Alle Nutzer warnen:** `hinweis.json` in `Andromedock-Releases` anlegen. Leeren oder löschen beendet die Warnung.

```json
[{ "id": "2026-12-a", "from": "0.15.0", "to": "0.15.0",
   "de": "Version 0.15.0 kann Spielstände beschädigen. Bitte aktualisiere.",
   "en": "Version 0.15.0 can damage saved games. Please update.",
   "link": "https://github.com/itmkoeln/Andromedock-Releases/releases" }]
```

**Einsendungen annehmen:** Belegungen und Erfahrungen kommen als [Issue](https://github.com/itmkoeln/Andromedock/issues). Ansehen und das passende Etikett vergeben, dann landen sie von selbst bei allen: `belegung-angenommen` (in `belegungen/liste.json`) oder `kompatibel-angenommen` (in `kompatibilitaet/liste.json`). Zum Entfernen den Eintrag dort löschen.

## Datenschutz / Privacy

Andromedock hat keine Konten, keine Werbung und keine Statistik. Es verbindet sich nur mit GitHub (Updates, Hinweise, Listen der Belegungen und Erfahrungen) und Google (Android herunterladen). Berichte verlassen den PC erst, wenn du sie selbst abschickst. Für Android, den Play Store und die Spiele gelten die Bestimmungen ihrer Anbieter.

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it, except for downloading updates, notices and the lists of key mappings and compatibility reports from GitHub and Android from Google. Android, the Play Store and games are subject to their providers’ terms.

## Signatur / Code signing

Die Setup-Datei ist noch nicht signiert. Gebaut wird sie ausschließlich auf GitHub aus diesem Quellcode. / The installer is not signed yet. It is built on GitHub from this source code only. Maintainer and release approver: [itmkoeln](https://github.com/itmkoeln).

## Nächste Schritte

1. Setup signieren

## Lizenz

MIT, siehe `LICENSE.txt`. Alles Fremde im Quellcode und im Setup steht mit Lizenz in `THIRD-PARTY-NOTICES.txt` und im Ordner `licenses`. Jeder Build prüft, ob dort etwas fehlt. Nach einem Wechsel der Velopack-Version `tools/velopack-licenses.py` ausführen.
