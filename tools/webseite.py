"""Schreibt die Webseite nach docs/, auf Deutsch und Englisch aus denselben Bausteinen. Nach einer Textänderung: python tools/webseite.py"""
import pathlib

HOME = "https://itmkoeln.github.io/Andromedock/"
RELEASES = "https://github.com/itmkoeln/Andromedock-Releases/releases"
SOURCE = "https://github.com/itmkoeln/Andromedock"
DISCORD = "https://itm.ovh/discord-andromedock"

DE = dict(
    lang="de", other="en/", other_name="English", up="", title="Andromedock", window="Andromedock",
    description="Android-Spiele unter Windows 11 in einem eigenen Fenster. Kostenlos, quelloffen und ohne Werbung.",
    nav=[("#funktionen", "Funktionen"), ("#voraussetzungen", "Voraussetzungen"), ("#fragen", "Fragen")],
    h1="Android-Spiele auf deinem Windows-PC",
    lead="Andromedock richtet Android ein, holt deine Spiele aus dem Play Store und startet sie in einem eigenen Fenster.",
    download="Herunterladen", source="Quellcode ansehen", small="Kostenlos und quelloffen, ohne Werbung. Beta für Windows 11.",
    alt_library="Bibliothek von Andromedock mit sechs Spielen", sample="Die Spiele auf den Bildern sind erfunden, die Oberfläche ist echt.",
    steps_title="In drei Schritten zum ersten Spiel",
    steps=[("Installieren", "Setup herunterladen und starten. Administratorrechte braucht es dafür nicht."),
           ("Android einrichten", "Andromedock prüft deinen PC, bereitet Windows vor und lädt Android direkt von Google, etwa 2 bis 3 GB. Dabei fragt Windows einmal nach Administratorrechten, und danach kann ein Neustart nötig sein."),
           ("Spielen", "Im Play Store anmelden und ein Spiel installieren, oder eine App-Datei ins Fenster ziehen.")],
    graphics_title="Scharf und flüssig, mit jeder Grafikkarte",
    graphics_text="Alle Einstellungen gelten für alle Spiele oder nur für eines.",
    graphics=[("Bis 4K", "Oder automatisch passend zu deinem PC."), ("So schnell wie dein Monitor", "Mehr als 60 Bilder pro Sekunde, wenn das Spiel mitmacht."),
              ("Hochskalieren mit FSR 1", "Weniger berechnen, trotzdem ein scharfes Vollbild. Läuft auf AMD, Intel und Nvidia."),
              ("Android 11, 14, 16 oder 17", "Andromedock sagt dir, welches zum Spiel passt.")],
    alt_game="Seite eines Spiels mit Startknopf und Einstellungen",
    room_title="Vom Sofa aus", room_text="Der Wohnzimmer-Modus zeigt deine Bibliothek groß auf dem Fernseher. Auswählen, spielen und beenden geht ganz mit dem Gamepad, ob Xbox, DualShock 4 oder DualSense.",
    alt_room="Wohnzimmer-Modus mit großen Spielekacheln",
    more_title="Was sonst noch drinsteckt", test="Testfunktion",
    more=[("Tasten belegen", "Tippen, Halten, Wischen, Schnellfeuer und Stick, für jedes Spiel eigene. Belegungen lassen sich mit anderen teilen.", 0),
          ("Aufnehmen", "Bildschirmfoto mit F8, Video mit Spielton mit F9. Mit F10 speicherst du auf Wunsch die letzten 30 Sekunden.", 0),
          ("Spielstände sichern", "Von selbst einmal pro Woche und vor jedem Update. Zurückspielen geht direkt in der App.", 0),
          ("Dateien austauschen", "Bilder und andere Dateien ins Fenster ziehen, und wieder zurückholen.", 0),
          ("Profile für die Familie", "Eigenes Google-Konto und eigene Spielstände. Für Kinder mit PIN und täglicher Spielzeit.", 1),
          ("Zwei Spiele gleichzeitig", "In zwei Fenstern, jedes mit seinem eigenen Android.", 1)],
    needs_title="Das braucht dein PC",
    needs=[("Windows", "Windows 11. Windows 10 ab Version 2004 geht auch, ist aber nicht das Ziel."), ("Prozessor", "Intel oder AMD mit Virtualisierung. PCs mit ARM-Prozessor gehen noch nicht."),
           ("Arbeitsspeicher", "Mindestens 8 GB, besser 16 GB."), ("Speicherplatz", "Etwa 30 GB frei."), ("Grafik", "Jede mit Direct3D 11, egal von welchem Hersteller.")],
    faq_title="Fragen und Antworten",
    faq=[("Warum warnt Windows beim Setup?", "Das Setup ist noch nicht signiert, deshalb kennt Windows den Herausgeber nicht. Wähle „Weitere Informationen“ und dann „Trotzdem ausführen“. Gebaut wird es auf GitHub aus dem öffentlichen Quellcode."),
         ("Laufen alle Spiele?", "Nein. Manche Spiele prüfen, ob sie auf einem Handy laufen, und starten dann nicht. Andromedock umgeht solche Prüfungen nicht. In der App siehst du, welche Erfahrungen andere mit einem Spiel gemacht haben."),
         ("Was kostet es?", "Nichts. Der Quellcode steht unter der MIT-Lizenz."),
         ("Welche Daten sammelt Andromedock?", "Keine. Es gibt kein eigenes Konto, keine Werbung und keine Statistik. Die App verbindet sich mit GitHub für Updates und Listen und mit Google für Android. Für Android, den Play Store und die Spiele gelten die Bestimmungen ihrer Anbieter."),
         ("Was passiert beim Deinstallieren?", "Android und deine Spielstände bleiben im Ordner %LocalAppData%\\Andromedock liegen. Wer sie nicht mehr braucht, löscht den Ordner.")],
    end_title="Lust auf eine Runde?", end_text="Andromedock ist in der Beta. Wenn etwas hakt, hilft dir der Discord, und ein Bericht aus der App hilft mir.",
    privacy="Datenschutz", privacy_file="datenschutz.html",
    legal="Andromedock ist ein unabhängiges Projekt und basiert auf ApkStart. Android und Google Play sind Marken von Google LLC. Windows und Xbox sind Marken von Microsoft, DualShock und DualSense von Sony Interactive Entertainment, FidelityFX von AMD.",
    privacy_body=[("Diese Webseite", "Sie setzt keine Cookies, zählt keine Besuche und lädt nichts von fremden Servern nach. Auch die Schrift liegt hier."),
                  ("Hosting", 'Die Seite liegt bei GitHub Pages. GitHub, Inc. verarbeitet beim Aufruf technisch nötige Daten wie deine IP-Adresse, auch in den USA. Näheres steht in der <a href="https://docs.github.com/de/site-policy/privacy-policies/github-general-privacy-statement">Datenschutzerklärung von GitHub</a>.'),
                  ("Die App", "Andromedock hat keine Konten, keine Werbung und keine Statistik. Es verbindet sich mit GitHub für Updates, Hinweise und die Listen der Belegungen und Erfahrungen und mit Google, um Android herunterzuladen."),
                  ("Berichte", "Ein Fehlerbericht verlässt deinen PC erst, wenn du ihn selbst abschickst. Du siehst vorher den ganzen Text. Auf GitHub ist er danach öffentlich."),
                  ("Android und Spiele", "Für Android, den Play Store und die Spiele gelten die Bestimmungen ihrer Anbieter.")],
    back="Zur Startseite",
)
EN = dict(
    lang="en", other="../", other_name="Deutsch", up="../", title="Andromedock", window="Andromedock",
    description="Android games on Windows 11 in a window of their own. Free, open source and without ads.",
    nav=[("#funktionen", "Features"), ("#voraussetzungen", "Requirements"), ("#fragen", "Questions")],
    h1="Android games on your Windows PC",
    lead="Andromedock sets up Android, gets your games from the Play Store and runs them in a window of their own.",
    download="Download", source="View source code", small="Free and open source, without ads. Beta for Windows 11.",
    alt_library="Andromedock library with six games", sample="The games in these pictures are made up, the interface is real.",
    steps_title="Three steps to your first game",
    steps=[("Install", "Download the installer and run it. It doesn’t need administrator rights."),
           ("Set up Android", "Andromedock checks your PC, prepares Windows and downloads Android directly from Google, about 2 to 3 GB. Windows asks for administrator rights once, and you may need to restart afterwards."),
           ("Play", "Sign in to the Play Store and install a game, or drag an app file into the window.")],
    graphics_title="Sharp and smooth on any graphics card",
    graphics_text="Every setting applies to all games or to just one.",
    graphics=[("Up to 4K", "Or chosen automatically to suit your PC."), ("As fast as your monitor", "More than 60 frames per second if the game supports it."),
              ("Upscaling with FSR 1", "Render less and still get a sharp full screen. Works on AMD, Intel and Nvidia."),
              ("Android 11, 14, 16 or 17", "Andromedock tells you which one suits the game.")],
    alt_game="A game’s page with start button and settings",
    room_title="From the sofa", room_text="Living room mode shows your library large on the TV. Choose, play and quit entirely with a gamepad: Xbox, DualShock 4 or DualSense.",
    alt_room="Living room mode with large game tiles",
    more_title="What else is inside", test="Experimental",
    more=[("Map your keys", "Tap, hold, swipe, rapid fire and stick, separate for every game. You can share key mappings with others.", 0),
          ("Record", "Screenshot with F8, video with game sound with F9. If you like, F10 saves the last 30 seconds.", 0),
          ("Back up your progress", "Automatically once a week and before every update. You restore them right in the app.", 0),
          ("Exchange files", "Drag pictures and other files into the window, and get them back again.", 0),
          ("Family profiles", "Separate Google accounts and saved games. For children with a PIN and a daily time limit.", 1),
          ("Two games at once", "In two windows, each with its own Android.", 1)],
    needs_title="What your PC needs",
    needs=[("Windows", "Windows 11. Windows 10 version 2004 or later works too, but isn’t the target."), ("Processor", "Intel or AMD with virtualization. PCs with an ARM processor don’t work yet."),
           ("Memory", "At least 8 GB, 16 GB is better."), ("Disk space", "About 30 GB free."), ("Graphics", "Any card with Direct3D 11, whoever made it.")],
    faq_title="Questions and answers",
    faq=[("Why does Windows warn about the installer?", "The installer isn’t signed yet, so Windows doesn’t know the publisher. Choose “More info” and then “Run anyway”. It is built on GitHub from the public source code."),
         ("Do all games work?", "No. Some games check whether they are running on a phone and refuse to start. Andromedock doesn’t bypass such checks. In the app you can see what others report about a game."),
         ("What does it cost?", "Nothing. The source code is available under the MIT license."),
         ("What data does Andromedock collect?", "None. There is no account of its own, no ads and no statistics. The app connects to GitHub for updates and lists, and to Google for Android. Android, the Play Store and the games are subject to their providers’ terms."),
         ("What happens when I uninstall it?", "Android and your saved games stay in the folder %LocalAppData%\\Andromedock. If you no longer need them, delete that folder.")],
    end_title="Fancy a game?", end_text="Andromedock is in beta. If something goes wrong, Discord can help you, and a report from the app helps me.",
    privacy="Privacy", privacy_file="privacy.html",
    legal="Andromedock is an independent project based on ApkStart. Android and Google Play are trademarks of Google LLC. Windows and Xbox are trademarks of Microsoft, DualShock and DualSense of Sony Interactive Entertainment, FidelityFX of AMD.",
    privacy_body=[("This website", "It sets no cookies, doesn’t count visits and loads nothing from other servers. The font is stored here too."),
                  ("Hosting", 'The site is hosted on GitHub Pages. When you open it, GitHub, Inc. processes technically necessary data such as your IP address, including in the USA. See the <a href="https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement">GitHub privacy statement</a>.'),
                  ("The app", "Andromedock has no accounts, no ads and no statistics. It connects to GitHub for updates, notices and the lists of key mappings and reports, and to Google to download Android."),
                  ("Reports", "A problem report only leaves your PC when you send it yourself. You see the whole text first. On GitHub it is public afterwards."),
                  ("Android and games", "Android, the Play Store and the games are subject to their providers’ terms.")],
    back="Back to the start page",
)


def picture(t, name, alt, extra=""):
    p = f'{t["up"]}bilder/{name}-{t["lang"]}'
    size = 'width="1888" height="1322"' if name != "wohnzimmer" else 'width="2088" height="1174"'
    return f'<picture><source srcset="{p}-dark.webp" media="(prefers-color-scheme:dark)"><img src="{p}-light.webp" {size} alt="{alt}"{extra}></picture>'


def head(t, path, title):
    here = HOME + ("en/" if t["lang"] == "en" else "")
    pair = ("", "en/") if path == "" else ("datenschutz.html", "en/privacy.html")
    return f'''<!DOCTYPE html>
<html lang="{t["lang"]}">
<head>
<meta charset="utf-8">
<title>{title}</title>
<meta name="viewport" content="width=device-width,initial-scale=1">
<meta name="description" content="{t["description"]}">
<link rel="canonical" href="{here}{path}">
<link rel="alternate" hreflang="de" href="{HOME}{pair[0]}">
<link rel="alternate" hreflang="en" href="{HOME}{pair[1]}">
<meta property="og:title" content="Andromedock"><meta property="og:description" content="{t["description"]}">
<meta property="og:image" content="{HOME}bilder/vorschau.jpg"><meta property="og:type" content="website">
<link rel="icon" href="{t["up"]}bilder/logo.png">
<link rel="stylesheet" href="{t["up"]}stil.css">
</head>
<body>
'''


def nav(t, home, other):
    links = "".join(f'<a class="weg" href="{home}{a}">{b}</a>' for a, b in t["nav"])
    return f'''<nav><a class="marke" href="{home or "#"}"><img src="{t["up"]}bilder/logo.png" width="40" height="40" alt="">Andromedock</a>{links}<a href="{other}" lang="{"en" if t["lang"] == "de" else "de"}">{t["other_name"]}</a></nav>'''


def foot(t):
    return f'''<footer class="band" style="padding-block:48px"><div class="in">
<ul><li><a href="{SOURCE}">GitHub</a></li><li><a href="{DISCORD}">Discord</a></li><li><a href="{RELEASES}">{t["download"]}</a></li><li><a href="{t["privacy_file"]}">{t["privacy"]}</a></li></ul>
<p>Copyright © 2026 Thomas Müller</p><p>{t["legal"]}</p>
</div></footer>
</body>
</html>
'''


def start(t):
    stars = "".join(f'<i class="stern" style="left:{(i * 37 + 11) % 100}%;top:{(i * 53 + 7) % 96}%;opacity:{.3 + i % 4 * .2:.1f}"></i>' for i in range(34))
    games = [("krake", "left:-10.5%;top:13%"), ("nacht", "right:-7%;top:-9%"), ("turm", "right:-10.5%;top:56%"), ("post", "left:-11%;top:68%")]
    orbit = '<svg class="bahn" viewBox="0 0 1000 400" fill="none" aria-hidden="true"><ellipse cx="500" cy="200" rx="490" ry="188" stroke="#7c8fd9" stroke-width="7"/><ellipse cx="500" cy="200" rx="440" ry="150" stroke="#f2b25c" stroke-width="4"/></svg>'
    rows = lambda items: "".join(f"<li><b>{a}</b><span>{b}</span></li>" for a, b in items)
    return head(t, "", f'Andromedock: {t["h1"]}') + f'''<header class="kopf"><div aria-hidden="true">{stars}</div><div class="in">
{nav(t, "", t["other"])}
<div class="titel"><h1>{t["h1"]}</h1><p>{t["lead"]}</p>
<div class="knoepfe"><a class="knopf" href="{RELEASES}">{t["download"]}</a><a class="knopf leise" href="{SOURCE}">{t["source"]}</a></div>
<p class="klein">{t["small"]}</p></div>
<div class="dock">{orbit}<div class="fenster" data-titel="Andromedock" style="color-scheme:dark"><img src="{t["up"]}bilder/bibliothek-{t["lang"]}-dark.webp" width="1888" height="1322" alt="{t["alt_library"]}"></div>
{"".join(f'<img class="spiel" src="{t["up"]}bilder/{n}.webp" width="192" height="192" alt="" style="{s}">' for n, s in games)}</div>
</div></header>
<main>
<section class="band"><div class="in"><h2>{t["steps_title"]}</h2>
<ol class="schritte">{"".join(f"<li><h3>{a}</h3><p>{b}</p></li>" for a, b in t["steps"])}</ol></div></section>
<section class="band soft" id="funktionen"><div class="in paar"><div><h2>{t["graphics_title"]}</h2><ul>{rows(t["graphics"])}</ul><p class="muted" style="margin-top:14px">{t["graphics_text"]}</p></div>
<div><div class="fenster" data-titel="Andromedock">{picture(t, "spiel", t["alt_game"], ' loading="lazy"')}</div></div></div></section>
<section class="band wohn"><div class="in mitte"><h2>{t["room_title"]}</h2><p class="muted">{t["room_text"]}</p>
<div class="tv"><img src="{t["up"]}bilder/wohnzimmer-{t["lang"]}-dark.webp" width="2088" height="1174" loading="lazy" alt="{t["alt_room"]}"></div></div></section>
<section class="band"><div class="in"><h2>{t["more_title"]}</h2>
<div class="liste">{"".join(f'<div><h3>{a}{f"""<span class="probe">{t["test"]}</span>""" if x else ""}</h3><p>{b}</p></div>' for a, b, x in t["more"])}</div>
<p class="muted" style="margin-top:40px;font-size:15px">{t["sample"]}</p></div></section>
<section class="band soft" id="voraussetzungen"><div class="in fragen"><h2>{t["needs_title"]}</h2><dl>{"".join(f"<dt>{a}</dt><dd>{b}</dd>" for a, b in t["needs"])}</dl></div></section>
<section class="band" id="fragen"><div class="in fragen"><h2>{t["faq_title"]}</h2><div>{"".join(f"<details{' open' if i == 0 else ''}><summary>{a}</summary><p>{b}</p></details>" for i, (a, b) in enumerate(t["faq"]))}</div></div></section>
<section class="band laden"><div class="in"><h2>{t["end_title"]}</h2><p>{t["end_text"]}</p><a class="knopf" href="{RELEASES}">{t["download"]}</a></div></section>
</main>
''' + foot(t)


def privacy(t):
    other = "en/privacy.html" if t["lang"] == "de" else "../datenschutz.html"
    return head(t, t["privacy_file"], f'{t["privacy"]}: Andromedock') + f'''<header class="kopf" style="padding-bottom:0"><div class="in">{nav(t, "index.html", other)}</div></header>
<main class="band"><div class="in"><div class="text"><h1>{t["privacy"]}</h1>
{"".join(f"<h2>{a}</h2><p>{b}</p>" for a, b in t["privacy_body"])}
<p style="margin-top:36px"><a href="index.html">{t["back"]}</a></p></div></div></main>
''' + foot(t)


docs = pathlib.Path(__file__).parent.parent / "docs"
for t in (DE, EN):
    folder = docs / ("en" if t["lang"] == "en" else "")
    folder.mkdir(exist_ok=True)
    (folder / "index.html").write_text(start(t), encoding="utf-8")
    (folder / t["privacy_file"]).write_text(privacy(t), encoding="utf-8")
