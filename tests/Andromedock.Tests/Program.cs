using System.IO.Compression;
using System.Text;
using Andromedock.Core;
using Andromedock.Core.Apk;
using Andromedock.Core.Play;
using Andromedock.Core.Runtime;
using Andromedock.Core.Setup;
using Andromedock.Tests;
using static Andromedock.Tests.Fixtures;

Console.OutputEncoding = Encoding.UTF8;

// Prüft gegen Googles echte Server, ob alle Pakete noch zu finden sind, und installiert das kleinste.
// Kleine Beispiel-App für den Test des Setups auf GitHub.
if (args is ["--write-sample", var sample])
{
    File.WriteAllBytes(sample, Zip(("AndroidManifest.xml", Axml(Manifest())), ("classes.dex", new byte[16])));
    return 0;
}

if (args is ["--write-library", var target])
{
    var app = App() with { PackageName = "de.beispiel.app", Label = "Beispiel" };
    return new LibraryStore(target).TrySave(new LibraryEntry(app, 34, DateTime.UtcNow)) ? 0 : 1;
}

// Nimmt eine Einsendung in die öffentliche Liste auf, siehe belegung.yml.
if (args is ["--accept-controls", var happening, var listFile])
{
    using var data = System.Text.Json.JsonDocument.Parse(File.ReadAllText(happening));
    var issue = data.RootElement.GetProperty("issue");
    try
    {
        var entry = SharedControls.FromSubmission(issue.GetProperty("body").GetString() ?? "", issue.GetProperty("user").GetProperty("login").GetString()!);
        File.WriteAllText(listFile, SharedControls.AddToList(File.ReadAllText(listFile), entry));
        Console.WriteLine($"{entry.Package}: {entry.Bindings.Count} Tasten");
        return 0;
    }
    catch (InvalidDataException e) { Console.Error.WriteLine(e.Message); return 1; }
}

if (args is ["--accept-report", var labeled, var reportList])
{
    using var data = System.Text.Json.JsonDocument.Parse(File.ReadAllText(labeled));
    var issue = data.RootElement.GetProperty("issue");
    string? changed = GameReport.Accept(File.ReadAllText(reportList), issue.GetProperty("body").GetString() ?? "", issue.GetProperty("user").GetProperty("login").GetString()!, DateOnly.FromDateTime(DateTime.UtcNow));
    if (changed is null) { Console.Error.WriteLine("Das ist keine gültige Meldung."); return 1; }
    File.WriteAllText(reportList, changed);
    return 0;
}

if (args is ["--check-google"])
{
    string folder = Directory.CreateTempSubdirectory("andromedock-").FullName;
    var sdk = new AndroidSdk(Path.Combine(folder, "sdk"), Path.Combine(folder, "avd"));
    using var http = new HttpClient();
    var installer = new AndroidInstaller(sdk, http);
    foreach (var profile in AndroidProfile.All)
    {
        var plan = await installer.PlanAsync(profile);
        Console.WriteLine($"{profile.Name}: {string.Join(", ", plan.Packages.Select(p => $"{p.Path} {p.Size >> 20} MB"))}, Lizenzen {plan.Licenses.Count}");
    }
    var tools = await new AndroidRepository(http).FindAsync("platform-tools");
    await installer.InstallAsync(new SetupPlan(AndroidProfile.Android14, [tools]), new Progress<SetupProgress>());
    Console.WriteLine($"platform-tools installiert: {sdk.HasPackage("platform-tools")}, adb: {File.Exists(sdk.Adb)}");
    Directory.Delete(folder, true);
    return 0;
}

// Mit Dateipfaden als Argument: echte Apps analysieren statt Tests ausführen.
if (args.Length > 0)
{
    foreach (string path in args) Inspect(path);
    return 0;
}

int failed = 0, passed = 0;
string temp = Directory.CreateTempSubdirectory("andromedock-").FullName;

Test("Manifest: Grunddaten, UTF-8 und UTF-16, auch ohne Attributnamen", () =>
{
    foreach (bool utf8 in new[] { true, false })
    {
        var app = Read(Zip(("AndroidManifest.xml", Axml(Manifest(), utf8))));
        Equal("de.beispiel.app", app.PackageName);
        Equal("Beispiel", app.Label);
        Equal("1.2.3", app.VersionName);
        Equal(42L, app.VersionCode);
        Equal((26, 36), (app.MinSdk, app.TargetSdk));
        Equal("de.beispiel.app.Start", app.LaunchActivity);
    }
});

Test("App-Name: Wunschsprache, sonst Standard, nie eine fremde Sprache", () =>
{
    var apk = Zip(("AndroidManifest.xml", Axml(Manifest(label: Ref(Label, 0x7F010000)))),
        ("resources.arsc", Table(new(1, "Horloge", "fr"), new(1, "Clock"), new(1, "Uhr", "de"))));
    Equal("Uhr", Read(apk, "de").Label);
    Equal("Clock", Read(apk, "es").Label);
});

Test("Ressourcen: kompakte Einträge und Verweisketten", () =>
{
    var apk = Zip(("AndroidManifest.xml", Axml(Manifest(label: Ref(Label, 0x7F010000)))),
        ("resources.arsc", Table(new(1, "", Reference: 0x7F020000), new(2, "Ziel", Compact: true))));
    Equal("Ziel", Read(apk).Label);
});

Test("Ressourcen: Verweis auf sich selbst endet", () =>
{
    var apk = Zip(("AndroidManifest.xml", Axml(Manifest(label: Ref(Label, 0x7F010000)))),
        ("resources.arsc", Table(new Resource(1, "", Reference: 0x7F010000))));
    Equal("App", Read(apk).Label);
});

Test("Icon: Bitmap gewinnt gegen XML-Icon", () =>
{
    var apk = Zip(("AndroidManifest.xml", Axml(Manifest(icon: Ref(IconAttr, 0x7F010000)))),
        ("resources.arsc", Table(new(1, "res/a.xml", Density: 0xFFFE), new(1, "res/b.png", Density: 640))),
        ("res/a.xml", [1, 2, 3]), ("res/b.png", Png));
    True(Read(apk).Icon!.SequenceEqual(Png));
});

Test("Ausrichtung nach Android-Definition (0 = quer, 1 = hoch)", () =>
{
    AppOrientation Of(int? o) => Read(Zip(("AndroidManifest.xml", Axml(Manifest(orientation: o))))).Orientation;
    Equal(AppOrientation.Landscape, Of(0));
    Equal(AppOrientation.Portrait, Of(1));
    Equal(AppOrientation.Landscape, Of(6));
    Equal(AppOrientation.Portrait, Of(7));
    Equal(AppOrientation.Any, Of(4));
    Equal(AppOrientation.Any, Of(null));
});

Test("Split-Paket: Hauptteil und Architekturen werden zusammengeführt", () =>
{
    var app = Read(Zip(
        ("config.arm64_v8a.apk", Zip(("AndroidManifest.xml", Axml(Manifest(split: "config.arm64_v8a"))), ("lib/arm64-v8a/a.so", Elf(4096)))),
        ("base.apk", Zip(("AndroidManifest.xml", Axml(Manifest()))))));
    True(app.IsBundle);
    Equal("Beispiel", app.Label);
    Equal("arm64-v8a", string.Join(',', app.Abis));
    Equal(1, app.LegacyPageSizeLibraries["arm64-v8a"]);
});

Test("Unsichere Paketnamen werden abgelehnt", () =>
{
    foreach (string name in new[] { "../../x", "a.b;rm", "a.b\n", "ohnepunkt", "" })
        Fails(() => Read(Zip(("AndroidManifest.xml", Axml(Manifest(name))))));
});

Test("Kaputte Dateien liefern eine verständliche Meldung", () =>
{
    Fails(() => Read(Encoding.ASCII.GetBytes("kein zip")));
    Fails(() => Read(Zip(("readme.txt", [1]))));
    Fails(() => Read(Zip(("AndroidManifest.xml", []))));
});

Test("Zufällig beschädigte Dateien führen nie zu fremden Ausnahmen", () =>
{
    var random = new Random(1);
    byte[] manifest = Axml(Manifest(label: Ref(Label, 0x7F010000))), table = Table(new(1, "Uhr", "de"), new(1, "Clock"));
    for (int i = 0; i < 4000; i++)
    {
        byte[] m = [.. manifest], t = [.. table];
        byte[] target = i % 2 == 0 ? m : t;
        for (int n = 0; n < 3; n++) target[random.Next(target.Length)] = (byte)random.Next(256);
        try { Read(Zip(("AndroidManifest.xml", m), ("resources.arsc", t))); } catch (ApkFormatException) { }
    }
});

Test("Empfehlung: normale App bekommt Android 16", () => Equal(36, Recommended(App())));
Test("Empfehlung: reine ARM-App bekommt Android 14", () => Equal(34, Recommended(App(abis: ["arm64-v8a"]))));
Test("Empfehlung: App für API 37 bekommt Android 17", () => Equal(37, Recommended(App(min: 37, target: 37))));
Test("Empfehlung: Ziel-API 23 bekommt Android 14", () => Equal(34, Recommended(App(min: 19, target: 23))));
Test("Empfehlung: zu alte und reine 32-Bit-Apps bekommen Android 11", () =>
{
    Equal(30, Recommended(App(min: 9, target: 19)));
    foreach (string abi in new[] { "armeabi-v7a", "armeabi", "x86" }) Equal(30, Recommended(App(min: 9, target: 19, abis: [abi])));
    Equal(34, Recommended(App(abis: ["armeabi-v7a", "arm64-v8a"])));
    Equal(null, Recommended(App(min: 33, abis: ["armeabi-v7a"]))); // zu neu für 11, zu alt für den Rest
    Equal(null, Recommended(App(abis: ["mips"])));
});
Test("Android 17 warnt bei alten Bibliotheken und wenig RAM", () =>
{
    var app = App(abis: ["x86_64"]) with { LegacyPageSizeLibraries = new Dictionary<string, int> { ["x86_64"] = 2 } };
    Equal(2, CompatibilityAdvisor.Evaluate(app, 7.8).Single(r => r.Profile.ApiLevel == 37).Notes.Count);
    Equal(1, CompatibilityAdvisor.Evaluate(app, 15.7).Single(r => r.Profile.ApiLevel == 37).Notes.Count);
});

Test("Texte für die Oberfläche", () =>
{
    var summary = AppSummary.From(App() with { Label = "über", SizeBytes = 1572864 }, 32);
    Equal("Ü", summary.Initial);
    Equal("Version 1 · 1,5 MB · ohne nativen Code", string.Join(" · ", summary.Details));
    Equal("Empfohlen: Android 16", summary.Verdict);
    Equal("Android 16", summary.Profiles.Single(p => p.IsRecommended).Name);
    Equal("Diese App läuft mit keiner der angebotenen Android-Versionen.", AppSummary.From(App(abis: ["mips"]), 32).Verdict);
});

Test("Einstellungen: speichern, laden, beschädigte Datei überstehen", () =>
{
    string path = Path.Combine(temp, "neu", "settings.json");
    Equal(ThemeChoice.System, AppSettings.Load(path).Theme);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, "{\"Theme\":\"Dark\"}"); // Datei aus einer älteren Version
    True(AppSettings.Load(path) is { OwnWindow: true, Fullscreen: false });
    True(new AppSettings { Theme = ThemeChoice.Dark }.TrySave(path));
    Equal(ThemeChoice.Dark, AppSettings.Load(path).Theme);
    True(AppSettings.TryUpdate(path, s => s with { Resolution = RenderResolution.Uhd, Supersampling = Supersampling.X2 }));
    Equal(new AppSettings { Theme = ThemeChoice.Dark, Resolution = RenderResolution.Uhd, Supersampling = Supersampling.X2 }, AppSettings.Load(path));
    foreach (string broken in new[] { "", "{", "null", "{\"Theme\":\"Rosa\"}", "{\"Theme\":7}" })
    {
        File.WriteAllText(path, broken);
        Equal(ThemeChoice.System, AppSettings.Load(path).Theme);
    }
});

Test("Testrunde: Antworten bleiben, Fremdes auch, der Bericht nennt nur Eingetragenes", () =>
{
    string path = Path.Combine(temp, "testrunde.json");
    Equal("", TestRound.Load(path).Describe("1.0"));
    True(TestRound.TryUpdate(path, "ton", r => r with { Verdict = TestVerdict.Fails, Note = "knackt\nlaut", Version = "0.9" }));
    True(TestRound.TryUpdate(path, "spielstand", r => r with { Verdict = TestVerdict.Works, Version = "1.0" }));
    Equal("Spielstand bleibt: geht\nTon: geht nicht (Version 0.9): knackt laut", TestRound.Load(path).Describe("1.0"));
    Equal(2, TestRound.Load(path).Done);
    File.WriteAllText(path, """{"Results":{"ton":{"Verdict":"Works","Neu":1},"spaeter":{"Verdict":"Works"},"datei":null}}""");
    True(TestRound.TryUpdate(path, "spielstand", r => r with { Verdict = TestVerdict.Works }));
    True(File.ReadAllText(path) is var text && text.Contains("spaeter") && text.Contains("Neu"));
    Equal(2, TestRound.Load(path).Done);
    foreach (string broken in new[] { "", "null", "{\"Results\":null}", "{\"Results\":7}" })
    {
        File.WriteAllText(path, broken);
        Equal(0, TestRound.Load(path).Done);
        True(TestRound.TryUpdate(path, "ton", r => r with { Verdict = TestVerdict.Works }));
        Equal(1, TestRound.Load(path).Done);
    }
    Equal(TestRound.Steps.Count, TestRound.Steps.Select(s => s.Id).Distinct().Count());
});

Test("Emulator-Einstellungen: eigene Werte setzen, fremde behalten", () =>
{
    var plan = HardwarePlan.For(2048, AppOrientation.Landscape, 15.8, 16);
    Equal(new HardwarePlan(4096, 4, 1280, 720, 240), plan);
    Equal(new HardwarePlan(8192, 6, 1920, 1080, 360), HardwarePlan.For(2048, AppOrientation.Landscape, 191.7, 24));
    Equal(new HardwarePlan(3072, 2, 720, 1280, 240), HardwarePlan.For(2048, AppOrientation.Portrait, 7.8, 4));
    Equal(new HardwarePlan(8192, 6, 2560, 1440, 480), HardwarePlan.For(2048, AppOrientation.Any, 191.7, 24, new(RenderResolution.Qhd, Supersampling.Off, 2160)));
    Equal(new HardwarePlan(8192, 6, 2160, 3840, 720), HardwarePlan.For(2048, AppOrientation.Portrait, 191.7, 24, new(RenderResolution.Uhd, Supersampling.Off, 1440)));
    string config = AvdConfig.Patch("image.sysdir.1=x\r\nhw.lcd.width = 320\r\nskin.name=alt\r\n", plan);
    True(config.Contains("image.sysdir.1=x\n") && config.Contains("hw.lcd.width=1280\n"));
    True(!config.Contains("320") && !config.Contains("skin.name"));
    Equal(config, AvdConfig.Patch(config, plan));
    int Hz(int rate) => HardwarePlan.For(2048, AppOrientation.Any, 16, 8, RenderSettings.Default with { RefreshRate = rate }).RefreshRate;
    Equal((60, 144, 240), (Hz(0), Hz(144), Hz(500)));
    True(AvdConfig.Patch(config, plan with { Dpi = 1440 }).Contains("hw.lcd.density=640\n"));
    Equal(480, AvdConfig.BootDensity(480));
    True(AvdConfig.Patch(config, plan with { RefreshRate = 144 }).Contains("hw.lcd.vsync=144\n"));
});

Test("Supersampling rendert über der Monitorauflösung und bleibt unter 8K", () =>
{
    (int, int) Size(RenderResolution r, Supersampling s, int display) => new RenderSettings(r, s, display).Size(1080);
    Equal((1920, 1080), Size(RenderResolution.Auto, Supersampling.Off, 1440));
    Equal((3840, 2160), Size(RenderResolution.Auto, Supersampling.X15, 1440));
    Equal((5120, 2880), Size(RenderResolution.Auto, Supersampling.X2, 1440));
    Equal((1920, 1080), Size(RenderResolution.Fhd, Supersampling.Off, 2160));
    Equal((7680, 4320), Size(RenderResolution.Uhd, Supersampling.X2, 1440));
    Equal((7680, 4320), Size(RenderResolution.Auto, Supersampling.X2, 4320));
    Equal((2560, 1440), Size(RenderResolution.Auto, Supersampling.X2, 0));
    var odd = Size(RenderResolution.Auto, Supersampling.X15, 1050);
    True(odd.Item1 % 2 == 0 && odd.Item2 % 2 == 0);
});

Test("Bildrate: nur die Ebene des Spiels zählt", () =>
{
    const string dump = "totalFrames = 999\nlayerName = StatusBar#1\ntotalFrames = 500\n" +
        "layerName = a.b/a.b.Main#2\ntotalFrames = 3\nlayerName = SurfaceView[a.b/a.b.Main](BLAST)#3\ntotalFrames = 118\n" +
        "layerName = a.bc/x#4\ntotalFrames = 400\n";
    Equal(118, AdbClient.ParseFrames(dump, "a.b"));
    Equal(null, AdbClient.ParseFrames(dump, "x.y"));
});

Test("Rechenzeit aus /proc lesen, auch bei Klammern im Namen", () =>
{
    Equal(1.5, AdbClient.ParseCpuSeconds("12 (a) b) S 1 2 3 4 5 6 7 8 9 10 100 50 0 0"));
    Equal(null, AdbClient.ParseCpuSeconds("cat: /proc//stat: No such file"));
});

Test("Vergleich: Bildrate zuerst, bei Gleichstand die Rechenzeit", () =>
{
    TestRun Run(string android, double fps, double? cpu, int count = 20, string render = "1920 × 1080")
    {
        var run = new TestRun("a.b", android, render);
        for (int i = 0; i < 5; i++) run.Add(new Sample(1, 9)); // Aufwärmen zählt nicht
        for (int i = 0; i < count; i++) run.Add(new Sample(fps, cpu));
        return run;
    }
    string Text(params TestRun[] runs) => Comparison.Describe(runs, "a.b");
    True(Text(Run("Android 14", 60, 1.2)).Contains("Android 14: 60 Bilder/s (Spitze 60), 20,0 ms Rechenzeit pro Bild"));
    True(!Text(Run("Android 14", 60, 1.2)).Contains("Reserven") && Text(Run("Android 14", 28, 0.406)).Contains("14,5 ms Rechenzeit pro Bild, Prozessor hat Reserven"));
    True(Text(Run("Android 14", 40, 1), Run("Android 16", 60, 1)).EndsWith("Android 16 liefert 50% mehr Bilder als Android 14.") ||
         Text(Run("Android 14", 40, 1), Run("Android 16", 60, 1)).EndsWith("Android 16 liefert 50 % mehr Bilder als Android 14."));
    True(Text(Run("Android 14", 60, 1), Run("Android 16", 60, 2)).Contains("Android 14 braucht 50"));
    True(Text(Run("Android 14", 60, 1), Run("Android 16", 60, null)).EndsWith("gleich schnell."));
    True(Text(Run("Android 14", 60, 1), Run("Android 16", 60, 1, 3)).Contains("noch zu kurz gemessen"));
    True(!Text(Run("Android 14", 40, 1), Run("Android 16", 60, 1, render: "4K")).Contains("mehr Bilder"));
    Equal("", Comparison.Describe([Run("Android 14", 60, 1)], "x.y"));
});

Test("Mehr Bilder: Grenze des Spiels erkennen, sonst weniger Auflösung raten", () =>
{
    string Advice(double fps, double cpu, int lines, int refresh, int count = 20)
    {
        var run = new TestRun("a.b", "Android 14", "", lines: lines, refreshRate: refresh);
        for (int i = 0; i < 5 + count; i++) run.Add(new Sample(fps, cpu));
        return run.Advice();
    }
    True(Advice(29, 0.52, 2160, 100).Contains("selbst auf 30"));
    True(Advice(60, 0.5, 2160, 100).Contains("selbst auf 60"));
    True(Advice(42, 0.5, 2160, 60).Contains("1440p"));
    Equal("", Advice(42, 0.5, 1080, 60));
    Equal("", Advice(42, 2, 2160, 60)); // da bremst der Prozessor
    Equal("", Advice(60, 0.5, 2160, 60)); // mehr zeigt der Monitor nicht
    Equal("", Advice(29, 0.5, 2160, 60, 3));
});

Test("Schnellstart: nur nach sauberem Ende, sonst gingen Spielstände verloren", () =>
{
    if (OperatingSystem.IsWindows()) return;
    var sdk = FakeSdk("""
        case "$*" in
          *"emu avd name"*) [ -f "$D/on" ] && echo andromedock-34 || exit 1;;
          *ce_available*) echo true;;
          *boot_completed*) [ -f "$D/on" ] && echo 1 || exit 1;;
          *"emu kill"*) rm -f "$D/on";;
          *install*) echo Success;;
        esac
        """, """
        [ "$1" = "-accel-check" ] && exit 0
        echo "$@" >> "$D/emu.log"; sleep 1.2; touch "$D/on"; while [ -f "$D/on" ]; do sleep 0.1; done
        [ -f "$D/crash" ] && exit 1
        [ -f "$D/unsaved" ] && echo "INFO | Saving snapshot 'default_boot' took 0 ms" || echo "INFO | Saving snapshot 'default_boot' took 3309 ms"
        """, out string log);
    var app = Read(Zip(("AndroidManifest.xml", Axml(Manifest(orientation: 1)))));
    var said = new List<string>();
    // Jedes Mal eine neue Sitzung, wie nach einem Neustart von Andromedock.
    string Run(Func<GameSession, IProgress<string>, Task> start)
    {
        said.Clear();
        var session = new GameSession(sdk);
        start(session, new Andromedock.Tests.DirectText(said.Add)).Wait();
        session.StopAsync().Wait();
        return File.ReadAllLines(Path.Combine(log, "emu.log"))[^1];
    }
    string Play(RenderSettings? render = null) => Run((s, p) => s.PlayAsync(app, AndroidProfile.Android14, 16, p, render));
    bool IsQuick(string command) => !command.Contains("-no-snapshot-load");
    bool Said(string part) => said.Any(s => s.Contains(part));

    True(IsQuick(Play()) && Said("Der erste Start"));
    True(IsQuick(Play()) && Said("gestartet… ") && !Said("dauert"));
    True(IsQuick(Play(RenderSettings.Default with { RefreshRate = 100 })) && Said("Einstellungen sind andere"));
    // Der Desktop übernimmt, was zuletzt lief, statt den Schnellstart zu verderben.
    Run((s, p) => s.OpenDesktopAsync(AndroidProfile.Android14, 16, p));
    True(!Said("dauert") && File.ReadAllText(sdk.AvdConfig(AndroidProfile.Android14)).Contains("hw.lcd.vsync=100"));

    foreach (string trouble in new[] { "crash", "unsaved" })
    {
        File.WriteAllText(Path.Combine(log, trouble), "");
        True(IsQuick(Play(RenderSettings.Default with { RefreshRate = 100 })));
        File.Delete(Path.Combine(log, trouble));
        True(!IsQuick(Play(RenderSettings.Default with { RefreshRate = 100 })) && Said("nicht sauber beendet"));
        True(IsQuick(Play(RenderSettings.Default with { RefreshRate = 100 })));
    }
    File.WriteAllText(Path.Combine(Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, "letzter-lauf.json"), "{ kaputt");
    True(!IsQuick(Play()));
});

Test("Android 14 nach 16 mitnehmen: Daten von dort, Gerät von hier", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"), "mia");
    string DeviceOf(AndroidProfile profile) => Path.GetDirectoryName(sdk.AvdConfig(profile))!;
    string Error(Func<Task> action) { try { action().GetAwaiter().GetResult(); return ""; } catch (PlayException e) { return e.GetType().Name; } }
    string old = Directory.CreateDirectory(DeviceOf(AndroidProfile.Android14)).FullName, now = DeviceOf(AndroidProfile.Android16);
    var backups = new DeviceBackup(sdk, AndroidProfile.Android16);
    True(backups.Older is null && Error(() => backups.TakeOverAsync(DateTime.Now)) == "PlayException");
    foreach (string name in new[] { "userdata-qemu.img", "userdata-qemu.img.qcow2", "encryptionkey.img", "encryptionkey.img.qcow2", "config.ini", "cache.img", "letzter-lauf.json" }) File.WriteAllText(Path.Combine(old, name), "vierzehn");
    True(backups.Older == AndroidProfile.Android14 && new DeviceBackup(sdk, AndroidProfile.Android17).Older is null && new DeviceBackup(sdk, AndroidProfile.Android14).Older is null);
    True(new DeviceBackup(sdk with { Person = "" }, AndroidProfile.Android16).Older is null); // nur dieselbe Person
    Equal("SetupRequiredException", Error(() => backups.TakeOverAsync(DateTime.Now)));

    Directory.CreateDirectory(now);
    File.WriteAllText(Path.Combine(now, "config.ini"), "sechzehn");
    backups.TakeOverAsync(new DateTime(2026, 12, 1)).Wait(); // eingerichtet, aber noch nie gestartet
    Equal(0, backups.List().Count);
    string Content() => string.Join(", ", Directory.GetFiles(now).Order(StringComparer.Ordinal).Select(f => $"{Path.GetFileName(f)} {File.ReadAllText(f)}"));
    const string taken = "config.ini sechzehn, encryptionkey.img vierzehn, encryptionkey.img.qcow2 vierzehn, userdata-qemu.img vierzehn, userdata-qemu.img.qcow2 vierzehn";
    Equal(taken, Content());

    File.WriteAllText(Path.Combine(now, "userdata-qemu.img.qcow2"), "eigener Stand");
    Directory.CreateDirectory(Path.Combine(now, "snapshots", "default_boot"));
    backups.TakeOverAsync(new DateTime(2026, 12, 2)).Wait();
    Equal(taken, Content());
    True(!Directory.Exists(Path.Combine(now, "snapshots")) && Directory.GetFiles(old).Length == 7);
    var before = backups.List().Single();
    True(before.Kind == BackupKind.BeforeRestore);
    backups.RestoreAsync(before, new DateTime(2026, 12, 3)).Wait();
    Equal("eigener Stand", File.ReadAllText(Path.Combine(now, "userdata-qemu.img.qcow2")));

    using var stopped = new CancellationTokenSource();
    stopped.Cancel();
    try { backups.TakeOverAsync(DateTime.Now, null, stopped.Token).GetAwaiter().GetResult(); throw new Exception("nicht abgebrochen"); }
    catch (OperationCanceledException) { }
    Equal("eigener Stand", File.ReadAllText(Path.Combine(now, "userdata-qemu.img.qcow2")));
});

Test("Eine geöffnete Sicherung bleibt beim Aufräumen ganz", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    string device = Directory.CreateDirectory(Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!).FullName;
    File.WriteAllText(Path.Combine(device, "userdata-qemu.img.qcow2"), "x");
    File.WriteAllText(Path.Combine(device, "a.img"), "x");
    var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
    var first = backups.CreateAsync(BackupKind.Manual, new DateTime(2026, 1, 1)).Result;
    void More(int from) { for (int day = from; day < from + 3; day++) backups.CreateAsync(BackupKind.Manual, new DateTime(2026, 1, day)).Wait(); }
    using (new FileStream(Path.Combine(first.Folder, "userdata-qemu.img.qcow2"), FileMode.Open, FileAccess.Read, FileShare.Read)) More(2);
    if (OperatingSystem.IsWindows()) True(backups.List().Count == 4 && File.Exists(Path.Combine(first.Folder, "a.img")));
    More(5);
    Equal("7, 6, 5", string.Join(", ", backups.List().Select(b => b.Created.Day)));
    backups.Remove(backups.List()[0]);
    Equal(2, Directory.GetDirectories(backups.Home).Length);
});

Test("Split-Paket vorbereiten: passende Teile, Zusatzdaten, Aufräumen", () =>
{
    byte[] Part(string? split) => Zip(("AndroidManifest.xml", Axml(Manifest(split: split))));
    byte[] Native(string split, string abi) => Zip(("AndroidManifest.xml", Axml(Manifest(split: split))), ($"lib/{abi}/a.so", Elf(4096)));
    var app = Read(Zip(("base.apk", Part(null)), ("a.apk", Native("config.arm64_v8a", "arm64-v8a")),
        ("b.apk", Native("config.armeabi_v7a", "armeabi-v7a")), ("c.apk", Part("config.de")), ("c2.apk", Part("config.de")),
        ("Android/obb/x/main.1.x.obb", [1]), ("Android/obb/x/bö;se.obb", [1])));
    string folder;
    using (var files = PackageFiles.Prepare(app))
    {
        Equal(3, files.Apks.Count);
        Equal("main.1.x.obb", string.Join(',', files.Obbs.Select(Path.GetFileName)));
        folder = Path.GetDirectoryName(files.Apks[0])!;
    }
    True(!Directory.Exists(folder));
});

Test("Ablauf mit nachgebautem Emulator: starten, installieren, messen, beenden", () =>
{
    if (OperatingSystem.IsWindows()) return; // die Attrappen sind Shell-Skripte
    var sdk = FakeSdk("""
        echo "$@" >> "$D/adb.log"
        case "$*" in
          *"emu avd name"*) [ -f "$D/on" ] && echo andromedock-34 || exit 1;;
          *ce_available*) echo true;;
          *boot_completed*) [ -f "$D/on" ] && echo 1 || { echo "device offline"; exit 1; };;
          *"emu kill"*) rm -f "$D/on";;
          *install*) echo Success;;
          *-dump*) printf 'layerName = SurfaceView[de.beispiel.app/x]#1\ntotalFrames = 60\n';;
        esac
        """, """
        [ "$1" = "-accel-check" ] && exit 0
        echo "$QEMU_DSOUND_LATENCY_MILLIS" > "$D/env.log"
        echo "$@" > "$D/emu.log"; sleep 1; touch "$D/on"; while [ -f "$D/on" ]; do sleep 0.1; done
        """, out string log);
    var session = new GameSession(sdk);
    var app = Read(Zip(("AndroidManifest.xml", Axml(Manifest(orientation: 0)))));
    session.PlayAsync(app, AndroidProfile.Android14, 16, new Progress<string>()).Wait();
    True(session.IsRunning && session.BootTime > TimeSpan.Zero);
    Equal("1280 × 720, 60 Hz", session.RenderLabel);
    Equal((1280, 720), session.ScreenSize);
    True(!File.ReadAllText(Path.Combine(log, "emu.log")).Contains("-no-snapshot-load"));
    session.PlayAsync(app, AndroidProfile.Android14, 16, new Progress<string>(), fresh: true).Wait();
    True(File.ReadAllText(Path.Combine(log, "emu.log")).Contains("-no-snapshot-load"));
    Thread.Sleep(600);
    True(session.MeasureAsync().Result is { Fps: > 1 and < 110 });
    session.StopAsync().Wait();
    True(!session.IsRunning);
    string adb = File.ReadAllText(Path.Combine(log, "adb.log"));
    True(adb.Contains("-s emulator-5580 install -r") && adb.Contains("am start -W -n 'de.beispiel.app/de.beispiel.app.Start'") && adb.Contains("wm density 240"));
    True(adb.LastIndexOf("am force-stop de.beispiel.app") is var closed && closed > adb.LastIndexOf("am start") && closed < adb.LastIndexOf("emu kill"));
    // Erst schließen, dann alles auf die Platte, dann beenden. Sonst fehlten in Sicherungen die letzten Sekunden.
    True(adb.LastIndexOf("shell sync") is var flushed && flushed > adb.LastIndexOf("am force-stop") && flushed < adb.LastIndexOf("emu kill"));
    True(File.ReadAllText(Path.Combine(log, "emu.log")).Contains("-avd andromedock-34 -port 5580 -gpu host"));
    True(File.ReadAllText(Path.Combine(log, "emu.log")).Contains("-audio dsound") && File.ReadAllText(Path.Combine(log, "env.log")).Trim() == "60");
});

Test("Bibliothek: installierte Apps aufnehmen, aktualisieren, ausblenden, entfernen", () =>
{
    var found = LibrarySync.ParseInstalled("package:a.b versionCode:7\npackage:c.d versionCode:4294967301\nWARNING: x\nok\n");
    Equal("a.b 7, c.d 5", string.Join(", ", found.Select(f => $"{f.Key} {f.Value}")));
    Equal(1, LibrarySync.ParsePaths("package:/data/app/~~aB-_1==/a.b-x==/base.apk\npackage:/system/app/x.apk\npackage:/data/app/$(x)/base.apk").Count);

    // Wie aus dem Play Store: im Hauptteil nur ein Vektor-Icon, das echte Bild im Teil für die Bildschirmdichte.
    byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];
    string folder = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, main = Path.Combine(folder, "base.apk"), image = Path.Combine(folder, "split.apk");
    var manifest = Manifest(icon: Ref(IconAttr, 0x7F010000), label: Ref(Label, 0x7F020000));
    File.WriteAllBytes(main, Zip(("AndroidManifest.xml", Axml(manifest)),
        ("resources.arsc", Table(new Resource(1, "res/icon.xml", Density: 0xFFFE), new Resource(2, "Mein Spiel"))), ("res/icon.xml", Axml(new Node("vector", [])))));
    File.WriteAllBytes(image, Zip(("AndroidManifest.xml", Axml(Manifest(split: "config.xxhdpi"))), ("resources.arsc", Table(new Resource(1, "res/icon.png", Density: 480))), ("res/icon.png", png)));
    Equal(null, ApkReader.ReadInstalled(main, [], []).Icon);
    var app = ApkReader.ReadInstalled(main, [image], ["arm64-v8a"]);
    True(app is { Label: "Mein Spiel", LaunchActivity: "de.beispiel.app.Start", Icon: not null } && app.Icon.SequenceEqual(png) && app.Abis.SequenceEqual(["arm64-v8a"]));
    if (OperatingSystem.IsWindows()) return;

    var sdk = FakeSdk($$"""
        case "$*" in
          *"emu avd name"*) [ -f "$D/on" ] && echo andromedock-34 || exit 1;;
          *ce_available*) echo true;;
          *boot_completed*) [ -f "$D/on" ] && echo 1 || exit 1;;
          *"emu kill"*) rm -f "$D/on";;
          *"list packages -3"*) cat "$D/installed"; echo ok;;
          *"pm path de.beispiel.app"*) echo "package:/data/app/~~x==/a/base.apk"; echo "package:/data/app/~~x==/a/split_config.arm64_v8a.apk"; echo "package:/data/app/~~x==/a/split_config.xxhdpi.apk";;
          *"pm path"*) echo;;
          *pull*base.apk*) echo pull >> "$D/pulls"; cp '{{main}}' "$5";;
          *pull*xxhdpi*) cp '{{image}}' "$5";;
          *pull*) exit 1;;
        esac
        """, """
        [ "$1" = "-accel-check" ] && exit 0
        touch "$D/on"; while [ -f "$D/on" ]; do sleep 0.1; done
        """, out string log);
    string list = Path.Combine(log, "installed"), pulls = Path.Combine(log, "pulls");
    void Installed(string text) => File.WriteAllText(list, text);
    var library = new LibraryStore(Path.Combine(log, "library"));
    var session = new GameSession(sdk);
    Installed("package:de.beispiel.app versionCode:42\npackage:ohne.start versionCode:1\n");
    session.OpenDesktopAsync(AndroidProfile.Android14, 16, new Progress<string>()).Wait();

    var result = session.SyncLibraryAsync(library).Result;
    Equal("Mein Spiel", string.Join(",", result.Added));
    var entry = library.Load().Single();
    True(entry is { ApiLevel: 34, App: { VersionCode: 42, FilePath: "" } } && entry.App.Icon!.SequenceEqual(png));
    True(!session.SyncLibraryAsync(library).Result.Changed);
    Equal(1, File.ReadAllLines(pulls).Length); // Bekanntes wird nicht noch einmal geholt

    library.TrySave(entry with { ShortcutPath = "x.lnk", LastPlayed = new DateTime(2026, 1, 1) });
    Installed("package:de.beispiel.app versionCode:43\n");
    True(session.SyncLibraryAsync(library).Result is { Changed: true, Added.Count: 0 });
    True(library.Load().Single() is { App.VersionCode: 43, ShortcutPath: "x.lnk", LastPlayed.Year: 2026, LastPlayed.Month: 1 });

    library.Remove(library.Load().Single(), hide: true);
    True(!session.SyncLibraryAsync(library).Result.Changed && library.Load().Count == 0); // ausgeblendet bleibt ausgeblendet
    Installed("");
    session.SyncLibraryAsync(library).Wait();
    Installed("package:de.beispiel.app versionCode:43\n");
    Equal(1, session.SyncLibraryAsync(library).Result.Added.Count); // neu installiert

    library.TrySave(entry with { App = entry.App with { PackageName = "nur.in.sechzehn" }, ApiLevel = 36 });
    Installed("");
    True(session.SyncLibraryAsync(library).Result.Changed);
    Equal("nur.in.sechzehn", library.Load().Single().App.PackageName); // andere Android-Versionen bleiben unberührt
    session.StopAsync().Wait();
    True(!session.SyncLibraryAsync(library).Result.Changed && library.Load().Count == 1);
});

Test("Steuerung: Belegung speichern, Finger verteilen, Zeiger bewegen, Nachricht kodieren", () =>
{
    var store = new ControlStore(Path.Combine(temp, Path.GetRandomFileName()));
    TouchBinding one = new("Key:49", 0.25, 0.5), pad = new("Pad:X", 1, 1);
    Equal(0, store.Load("a.b").Count);
    True(store.TrySave("a.b", []) && !store.TrySave("../x", [one]));
    True(store.TrySave("a.b", [one, one with { X = 0.3 }, pad, new("Key:x", 0, 0), new("Key:50", 1.5, 0)]));
    True(store.Load("a.b").SequenceEqual([one, pad])); // Doppeltes und Ungültiges fällt weg
    True(store.TrySave("a.b", []) && store.Load("a.b").Count == 0);

    var mapper = new TouchMapper([one, pad], 1920, 1080);
    Equal(new Contact(480, 540, 1, true), mapper.Change("Key:49", true, 0).Single());
    True(mapper.Change("Key:49", true, 0).Length == 0 && mapper.Change("Key:50", true, 0).Length == 0);
    Equal(new Contact(1919, 1079, 2, true), mapper.Change("Pad:X", true, 0).Single());
    Equal(new Contact(480, 540, 1, false), mapper.Change("Key:49", false, 0).Single());
    Equal(1, mapper.Change("Key:49", true, 0).Single().Finger); // frei gewordener Finger wird wiederverwendet
    True(!mapper.IsMoving);
    True(mapper.ReleaseAll() is { Length: 2 } lifted && lifted.All(t => !t.Down) && !mapper.IsAnyDown);

    var screen = new PixelRect(0, 0, 1920, 1080);
    Equal((500.0, 500.0), StickPointer.Step(0.1, 0.1, 0.01, 500, 500, screen));
    True(StickPointer.Step(1, 0, 0.1, 500, 500, screen) is { X: > 600 and < 640, Y: 500 });
    True(StickPointer.Step(0, 1, 10, 500, 500, screen) is { X: 500, Y: 0 }); // nach oben, höchstens bis zum Rand

    Equal("00-00-00-00-0C-0A-0A-08-80-05-10-05-18-01-20-80-08", BitConverter.ToString(EmulatorTouch.Encode([new Contact(640, 5, 1, true)])));
    string info = Path.Combine(temp, "pid_1.ini");
    File.WriteAllText(info, "grpc.port=8580\ngrpc.token=ab==\n");
    using (var open = EmulatorTouch.Open(info)) True(open is not null);
    True(EmulatorTouch.Open(info + "x") is null);
    var emulatorLog = new EmulatorLog();
    emulatorLog.Add(@"INFO         | Advertising in: C:\Users\A B\AppData\Local\Temp\avd\running\pid_12.ini");
    Equal(@"C:\Users\A B\AppData\Local\Temp\avd\running\pid_12.ini", emulatorLog.ControlFile);
});

Test("Steuerung: Einrasten, Schnellfeuer, Wischen und Stick", () =>
{
    var latch = new TouchBinding("Key:49", 0.1, 0.1) { Kind = BindingKind.Latch };
    var rapid = new TouchBinding("Key:50", 0.2, 0.2) { Kind = BindingKind.Rapid };
    var swipe = new TouchBinding("Pad:X", 0.5, 0.5) { Kind = BindingKind.Swipe, ToX = 0.5, ToY = 0.1 };
    var keys = new TouchBinding("Stick:Wasd", 0.2, 0.8) { Kind = BindingKind.Stick, ToX = 0.3, ToY = 0.8 };
    var pad = keys with { Input = "Stick:Pad" };
    string Show(IEnumerable<Contact> touches) => string.Join(" ", touches.Select(t => $"{t.X},{t.Y},{t.Finger}{(t.Down ? "+" : "-")}"));

    var store = new ControlStore(Path.Combine(temp, Path.GetRandomFileName()));
    TouchBinding[] all = [latch, rapid, swipe, keys, pad];
    True(store.TrySave("a.b", [.. all, new("Key:87", 0, 0), swipe with { Input = "Key:1", ToX = null }, latch with { Input = "Key:2", ToX = 0.5 }, keys with { Input = "Key:3" }, new("Stick:Pad", 0, 0)]));
    True(store.Load("a.b").SequenceEqual(all)); // W gehört schon dem Stick, der Rest ist ungültig
    var folder = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    File.WriteAllText(Path.Combine(folder, "a.b.json"), """[{"Input":"Key:49","X":0.1,"Y":0.2},{"Input":"Key:50","X":0.1,"Y":0.2,"Kind":"Kreisen"},null,7,{"Input":"Key:51","X":0.3,"Y":0.2,"Neu":1}]""");
    Equal("Key:49 Key:51", string.Join(" ", new ControlStore(folder).Load("a.b").Select(b => b.Input))); // eine unbekannte Art kostet nur sich selbst

    var mapper = new TouchMapper(all, 1000, 1000);
    True(mapper.UsesPadStick);
    Equal("100,100,1+", Show(mapper.Change("Key:49", true, 0)));
    Equal("", Show(mapper.Change("Key:49", true, 0)) + Show(mapper.Change("Key:49", false, 0))); // Wiederholung löst nicht
    Equal("100,100,1-", Show(mapper.Change("Key:49", true, 0)));
    mapper.Change("Key:49", false, 0);

    Equal("200,200,1+", Show(mapper.Change("Key:50", true, 0)));
    True(mapper.IsMoving);
    Equal("|200,200,1-||200,200,1+", string.Join("|", new long[] { 20, 50, 80, 100 }.Select(t => Show(mapper.Tick(t)))));
    Equal("200,200,1-", Show(mapper.Change("Key:50", false, 110)));
    mapper.Change("Key:50", true, 200);
    mapper.Tick(250);
    Equal("", Show(mapper.Change("Key:50", false, 260))); // war gerade schon abgehoben
    True(!mapper.IsMoving && !mapper.IsAnyDown);

    Equal("500,500,1+", Show(mapper.Change("Pad:X", true, 1000)));
    Equal("", Show(mapper.Change("Pad:X", false, 1010)));
    Equal("500,300,1+", Show(mapper.Tick(1060)));
    Equal("500,100,1+", Show(mapper.Tick(1500)));
    Equal("500,100,1-", Show(mapper.Tick(1510)));
    True(!mapper.IsAnyDown);

    Equal("200,800,1+", Show(mapper.Change("Key:87", true, 0)));
    Equal("200,700,1+", Show(mapper.Tick(5)));
    Equal("271,729,1+", Show(mapper.Change("Key:68", true, 0))); // schräg nicht weiter als gerade
    Equal("300,800,1+", Show(mapper.Change("Key:87", false, 0)));
    Equal("300,800,1-", Show(mapper.Change("Key:68", false, 0)));
    Equal("200,800,1+", Show(mapper.MovePadStick(0.5, 0)));
    Equal("", Show(mapper.MovePadStick(0, -0.5))); // vor dem ersten Ziehen nur das Ziel ändern
    Equal("200,850,1+", Show(mapper.Tick(5)));
    mapper.Change("Key:49", true, 0);
    Equal("200,850,1- 100,100,2-", Show(mapper.ReleaseAll()));
    Equal("", Show(mapper.MovePadStick(0.1, 0.1)));
});

Test("Makro: tippt der Reihe nach, einmal je Druck", () =>
{
    var macro = new TouchBinding("Key:49", 0.1, 0.1) { Kind = BindingKind.Macro, Steps = [new(0.2, 0.2, 100), new(0.3, 0.3, 500)] };
    string Show(IEnumerable<Contact> touches) => string.Join(" ", touches.Select(t => $"{t.X},{t.Y},{t.Finger}{(t.Down ? "+" : "-")}"));
    var mapper = new TouchMapper([macro, new("Key:50", 0.9, 0.9)], 1000, 1000);
    Equal("100,100,1+", Show(mapper.Change("Key:49", true, 0)));
    Equal("", Show(mapper.Change("Key:49", false, 10)));
    var seen = new List<string>();
    for (long t = 10; mapper.IsMoving; t += 10)
    {
        if (t == 200) Equal("900,900,2+", Show(mapper.Change("Key:50", true, t))); // andere Tasten gehen nebenher
        if (t == 210) Equal("", Show(mapper.Change("Key:49", true, t))); // mittendrin beginnt es nicht von vorn
        if (mapper.Tick(t) is { Length: > 0 } touches) seen.Add($"{t}: {Show(touches)}");
        True(t < 5000);
    }
    Equal("60: 100,100,1- | 100: 200,200,1+ | 160: 200,200,1- | 600: 300,300,1+ | 660: 300,300,1-", string.Join(" | ", seen));
    mapper.Change("Key:49", false, 1000);
    Equal("100,100,1+", Show(mapper.Change("Key:49", true, 1000)));
    Equal("900,900,2- 100,100,1-", Show(mapper.ReleaseAll().OrderByDescending(t => t.Finger)));

    var store = new ControlStore(Path.Combine(temp, Path.GetRandomFileName()));
    TouchBinding Wrong(int key, params MacroStep[] steps) => macro with { Input = $"Key:{key}", Steps = steps };
    True(store.TrySave("a.b", [macro, Wrong(50), Wrong(51, new MacroStep(2, 0, 100)), Wrong(52, new MacroStep(0, 0, 1)), Wrong(53, [.. Enumerable.Repeat(new MacroStep(0, 0, 100), 12)]),
        macro with { Input = "Key:54", Kind = BindingKind.Hold }, macro with { Input = "Key:55", ToX = 0.1, ToY = 0.2 }]));
    True(store.Load("a.b") is [{ Kind: BindingKind.Macro, Steps: { Length: 2 } saved }] && saved.SequenceEqual(macro.Steps));
    True(SharedControls.Read(new SharedControls("a.b", "Spiel", [macro]).Write()).Bindings is [{ Steps: { } shared }] && shared.SequenceEqual(macro.Steps));
    var most = Enumerable.Range(0, ControlStore.Limit).Select(i => Wrong(60 + i, [.. Enumerable.Repeat(new MacroStep(0.1234, 0.1234, 10000), TouchBinding.MaxSteps)])).ToList();
    True(System.Text.Encoding.UTF8.GetByteCount(new SharedControls("a.b", "Spiel", most).Write()) <= SharedControls.MaxFileBytes);
});

Test("Spielzeit: je Tag und Woche, ältere Angaben bleiben", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var games = new GameStore(Path.Combine(home, "games"));
    var library = new LibraryStore(Path.Combine(home, "library"));
    var today = new DateOnly(2026, 12, 24);
    True(PlayTime.Load(games, library, today) is { Week: 0, Games.Count: 0, Days.Count: 7 });
    library.TrySave(new LibraryEntry(App(), 34, DateTime.UtcNow));
    games.TryUpdate("a.b", g => g with { PlayedSeconds = 7200 }); // schon vor der Zählung je Tag
    games.TryUpdate("a.b", g => g.Add(60, today.AddDays(-70)).Add(60, today.AddDays(-7)).Add(60, today.AddDays(-6)).Add(60, today).Add(60, today));
    games.TryUpdate("c.d", g => g.Add(600, today.AddDays(-1)));
    games.TryUpdate("e.f", g => g.Add(59, today));
    True(games.Load("a.b") is { PlayedSeconds: 7500, Days.Count: 3 }); // der erste Tag ist zu alt
    var time = PlayTime.Load(games, library, today);
    Equal("c.d 600 600, A 7500 180", string.Join(", ", time.Games.Select(g => $"{g.Name} {g.Total} {g.Week}")));
    Equal("60 0 0 0 0 600 179", string.Join(" ", time.Days.Select(d => d.Seconds)));
    Equal(today, time.Days[^1].Day);
    File.WriteAllText(Path.Combine(home, "games", "c.d.json"), """{ "PlayedSeconds": 600, "Days": { "gestern": 5, "2026-12-24": 90 } }""");
    True(games.Load("c.d").PlayedSeconds == 600);
    True(games.TryUpdate("a.b", g => g.WithoutTime()) && games.Load("a.b") == new GameData());
});

Test("Sicherung als Datei: auf einem anderen PC einlesen und zurückspielen", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, file = Path.Combine(home, "x.andromedock");
    var profile = AndroidProfile.Android14;
    AndroidSdk Pc(string name, string person) => new(Path.Combine(home, name, "sdk"), Path.Combine(home, name, "avd"), person);
    string DeviceOf(AndroidSdk sdk, string? config)
    {
        string folder = Directory.CreateDirectory(Path.GetDirectoryName(sdk.AvdConfig(profile))!).FullName;
        if (config is not null) File.WriteAllText(Path.Combine(folder, "config.ini"), config);
        Directory.CreateDirectory(sdk.PackagePath(profile.SystemImage));
        File.WriteAllText(Path.Combine(sdk.PackagePath(profile.SystemImage), "vendor.img"), "");
        return folder;
    }
    // Kopf wie vom Emulator: Name der Vorlage am Ende des ersten Blocks, danach der Inhalt.
    void Disk(string path, string backing, int version = 3, byte features = 0)
    {
        byte[] name = System.Text.Encoding.UTF8.GetBytes(backing), disk = new byte[(1 << 16) + 4];
        new byte[] { 0x51, 0x46, 0x49, 0xFB, 0, 0, 0, (byte)version }.CopyTo(disk, 0);
        (disk[14], disk[15], disk[18], disk[19], disk[23], disk[79]) = (2, 0, (byte)(name.Length >> 8), (byte)name.Length, 16, features);
        name.CopyTo(disk, 512);
        "ENDE"u8.CopyTo(disk.AsSpan(1 << 16));
        File.WriteAllBytes(path, disk);
    }
    string data = "userdata-qemu.img.qcow2";

    var (first, second) = (Pc("eins", ""), Pc("zwei mit einem viel längeren Namen", "mia"));
    string device = DeviceOf(first, "eins");
    Disk(Path.Combine(device, data), @"C:\Users\Jörg\avd\andromedock-34.avd\userdata-qemu.img");
    Disk(Path.Combine(device, "vendor.img.qcow2"), "/alt/sdk/system-images/vendor.img");
    foreach (string name in new[] { "userdata-qemu.img", "hardware-qemu.ini", "emu-launch-params.txt" }) File.WriteAllText(Path.Combine(device, name), "eins");
    Directory.CreateDirectory(Path.Combine(device, "data", "misc"));
    File.WriteAllText(Path.Combine(device, "data", "misc", "a.txt"), "tief");
    var backups = new DeviceBackup(first, profile);
    var own = backups.CreateAsync(BackupKind.Manual, new DateTime(2026, 12, 20)).Result;
    double done = 0;
    backups.ExportAsync(own, file, new Direct(p => done = p)).Wait();
    True(done == 1 && Directory.GetFiles(home).Length == 1);
    Equal("Andromedock Android 14 2026-12-20.andromedock", backups.FileNameOf(own));
    using (var zip = ZipFile.OpenRead(file)) Equal("andromedock.json data/misc/a.txt userdata-qemu.img userdata-qemu.img.qcow2 vendor.img.qcow2", string.Join(" ", zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal)));

    string Refused(Func<Task> action)
    {
        try { action().GetAwaiter().GetResult(); }
        catch (PlayException e) { return e.Message; }
        throw new Exception("Es wurde kein Fehler gemeldet.");
    }
    var there = new DeviceBackup(second, profile);
    True(Refused(() => there.ImportAsync(file, DateTime.Now)).Contains("noch nicht eingerichtet"));
    string target = DeviceOf(second, "zwei");
    True(Refused(() => new DeviceBackup(second, AndroidProfile.Android16).ImportAsync(file, DateTime.Now)).Contains("gehört zu Android 14"));
    File.WriteAllText(Path.Combine(target, data), "bisher");
    var imported = there.ImportAsync(file, DateTime.Now).Result;
    True(imported.Kind == BackupKind.Imported && there.List().Single() == imported && there.HasChanged && there.IsWeeklyDue(new DateTime(2026, 12, 21)));
    Equal("bisher", File.ReadAllText(Path.Combine(target, data))); // erst Zurückspielen ändert etwas
    there.RestoreAsync(imported, DateTime.Now).Wait();
    Equal("zwei", File.ReadAllText(Path.Combine(target, "config.ini")));
    Equal("tief", File.ReadAllText(Path.Combine(target, "data", "misc", "a.txt")));
    Equal("userdata-qemu.img", Qcow2.BackingOf(Path.Combine(target, data)));
    Equal(Path.Combine(second.PackagePath(profile.SystemImage), "vendor.img"), Qcow2.BackingOf(Path.Combine(target, "vendor.img.qcow2")));
    True(File.ReadAllBytes(Path.Combine(target, data))[^4..].SequenceEqual("ENDE"u8.ToArray()));
    True(there.List().Count(b => b.Kind == BackupKind.BeforeRestore) == 1);

    // Beim gewöhnlichen Zurückspielen bleibt die Platte, wie der Emulator sie angelegt hat.
    byte[] usual = File.ReadAllBytes(Path.Combine(target, data));
    there.RestoreAsync(there.CreateAsync(BackupKind.Manual, new DateTime(2026, 12, 31)).Result, DateTime.Now).Wait();
    True(usual.SequenceEqual(File.ReadAllBytes(Path.Combine(target, data))));

    // Eingelesene verdrängen keine eigenen.
    for (int day = 1; day <= 3; day++) there.CreateAsync(BackupKind.Manual, new DateTime(2027, 1, day)).Wait();
    there.ImportAsync(file, DateTime.Now).Wait();
    there.ImportAsync(file, DateTime.Now).Wait();
    there.CreateAsync(BackupKind.Weekly, new DateTime(2027, 1, 4)).Wait();
    Equal("BeforeRestore 2, Imported 2, Manual 2, Weekly 1", string.Join(", ", there.List().GroupBy(b => b.Kind).OrderBy(g => $"{g.Key}").Select(g => $"{g.Key} {g.Count()}")));

    // Fremde oder beschädigte Dateien richten nichts an.
    int before = there.List().Count;
    void Broken(Action<ZipArchive> change)
    {
        string copy = Path.Combine(home, "kaputt.andromedock");
        File.Copy(file, copy, overwrite: true);
        using (var zip = ZipFile.Open(copy, ZipArchiveMode.Update)) change(zip);
        True(Refused(() => there.ImportAsync(copy, DateTime.Now)).Contains("beschädigt"));
        Equal(before, there.List().Count);
        True(!Directory.EnumerateDirectories(there.Home, "*.unfertig").Any());
    }
    string Text(ZipArchive zip) { using var reader = new StreamReader(zip.GetEntry("andromedock.json")!.Open()); return reader.ReadToEnd(); }
    void Replace(ZipArchive zip, string name, byte[] content) { zip.GetEntry(name)?.Delete(); using var stream = zip.CreateEntry(name).Open(); stream.Write(content); }
    Broken(zip => zip.GetEntry("andromedock.json")!.Delete());
    Broken(zip => zip.GetEntry("userdata-qemu.img")!.Delete());
    Broken(zip => Replace(zip, "userdata-qemu.img", "zwei"u8.ToArray()));
    Broken(zip => Replace(zip, "userdata-qemu.img", new byte[5000]));
    Broken(zip => Replace(zip, "andromedock.json", System.Text.Encoding.UTF8.GetBytes(Text(zip).Replace("data/misc/a.txt", "../../boese.txt"))));
    File.WriteAllText(Path.Combine(home, "text.andromedock"), "kein Archiv");
    True(Refused(() => there.ImportAsync(Path.Combine(home, "text.andromedock"), DateTime.Now)).Contains("beschädigt"));
    foreach (var (backing, features) in new[] { (@"C:\Windows\win.ini", (byte)0), ("/etc/passwd", (byte)0), ("userdata-qemu.img.qcow2", (byte)0), ("/x/userdata-qemu.img", (byte)4) })
    {
        // Eine Platte, die eine Datei dieses PCs als Vorlage nennt, könnte sie in Android sichtbar machen.
        string evil = Path.Combine(home, "boese.andromedock");
        Disk(Path.Combine(own.Folder, data), backing, features: features);
        backups.ExportAsync(own, evil).Wait();
        True(Refused(() => there.ImportAsync(evil, DateTime.Now)).Contains("beschädigt"));
    }
    foreach (string name in new[] { "../a", "a/../b", "/a", @"a\b", "C:/a", "a:b", "a.", "a//b", "config.ini", "Sicherung.json", "", ".." }) True(!DeviceBackup.IsSafe(name));
    True(DeviceBackup.IsSafe("a/b-c_1.img.qcow2"));

    using var stopped = new CancellationTokenSource();
    stopped.Cancel();
    try { backups.ExportAsync(own, Path.Combine(home, "nie.andromedock"), null, stopped.Token).GetAwaiter().GetResult(); throw new Exception("nicht abgebrochen"); }
    catch (OperationCanceledException) { }
    True(!Directory.EnumerateFiles(home, "nie*").Any());
});

Test("Aufnahme: Dateinamen, Größe, lückenloser Ton", () =>
{
    string folder = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var now = new DateTime(2026, 12, 24, 20, 15, 33);
    string first = CaptureFiles.PathFor(folder, "PvZ™ 2: Es/kommt", now, ".png");
    Equal("PvZ 2 Eskommt 2026-12-24 20-15-33.png", Path.GetFileName(first));
    File.WriteAllText(first, "");
    Equal("PvZ 2 Eskommt 2026-12-24 20-15-33 (2).png", Path.GetFileName(CaptureFiles.PathFor(folder, "PvZ™ 2: Es/kommt", now, ".png")));
    Equal((2560, 1440), CaptureFiles.VideoSize(3840, 2160));
    Equal((1440, 2560), CaptureFiles.VideoSize(2160, 3840));
    Equal((1280, 720), CaptureFiles.VideoSize(1281, 721));

    var sound = new AudioTimeline(1000, 1); // ein Wert je Millisekunde
    TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms);
    Equal(0, sound.Take(Ms(90)).Data.Length); // kleine Verspätung ist normal
    var (start, data) = sound.Take(Ms(150));
    Equal((0L, 130), (start, data.Length)); // Stille, mit etwas Luft für das, was gleich kommt
    sound.Add([1, 2, 3]);
    (start, data) = sound.Take(Ms(152));
    Equal("130: 1 2 3", $"{start}: {string.Join(" ", data)}");
    sound.Add([7]);
    (start, data) = sound.Take(Ms(400));
    True(start == 133 && data.Length == 247 && data[^1] == 7 && data[..^1].All(b => b == 0)); // die Lücke liegt davor
    Equal(20, sound.Take(Ms(400), flush: true).Data.Length);
    sound.Add(new byte[500]);
    Equal(10, sound.Take(Ms(410)).Data.Length); // zu viel auf einmal: auf die Uhr zurückholen
});

Test("Personen: erste bleibt, eigene Geräte, PIN, Spielzeit", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, path = Path.Combine(home, "people.json");
    True(People.Load(path) is { HasPin: false, HasChildren: false, All: [{ Id: "", IsChild: false }] });
    var kid = new Person(People.NewId(), "Mia", IsChild: true, MinutesPerDay: 60);
    True(People.TryUpdate(path, p => p.With(kid).WithPin("4711")));
    var people = People.Load(path);
    True(people.HasChildren && people.Find(kid.Id) == kid && people.Find("weg").Id == "" && people.Find(null).Id == "");
    True(people.Matches("4711") && !people.Matches("4712") && !people.Matches("") && !new People().Matches(""));
    True(!File.ReadAllText(path).Contains("4711"));
    True(People.IsPin("0000") && !People.IsPin("123") && !People.IsPin("12a4") && !People.IsPin("١٢٣٤"));
    True(People.TryUpdate(path, p => p.With(kid with { MinutesPerDay = 90 }).Without("")) && People.Load(path) is { All: [_, { MinutesPerDay: 90 }] });
    File.WriteAllText(path, """{"All":[{"Id":"../x","Name":"Böse"},{"Id":"ab","Name":"Tom","IsChild":true},{"Id":"ab","Name":"Doppelt"},null,{"Id":"","Name":"Kind","IsChild":true}],"Pin":"kaputt"}""");
    Equal("|ab", string.Join("|", People.Load(path).All.Select(p => p.Id))); // nur gültige, die erste kommt neu dazu
    True(!People.Load(path).Matches("kaputt"));

    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    Equal("andromedock-34", sdk.AvdName(AndroidProfile.Android14)); // wie immer, sonst wären alle Spielstände weg
    Equal("andromedock-34-ab", (sdk with { Person = "ab" }).AvdName(AndroidProfile.Android14));
    Equal(new LaunchRequest(null, "a.b", "ab"), LaunchRequest.Parse(["--play", "a.b", "--person", "ab"]));

    string use = Path.Combine(home, "heute.json");
    var today = new DateOnly(2026, 12, 24);
    Equal(TimeSpan.FromHours(1), DayUse.Load(use, today).Left(kid));
    True(DayUse.TryUpdate(use, today, u => u with { Seconds = u.Seconds + 3500 }));
    Equal(TimeSpan.FromSeconds(100), DayUse.Load(use, today).Left(kid));
    True(DayUse.TryUpdate(use, today, u => u with { Seconds = 9999 }));
    Equal(TimeSpan.Zero, DayUse.Load(use, today).Left(kid));
    True(DayUse.TryUpdate(use, today, u => u with { Seconds = 3600, ExtraMinutes = 15 }));
    Equal(TimeSpan.FromMinutes(15), DayUse.Load(use, today).Left(kid));
    Equal(TimeSpan.FromHours(1), DayUse.Load(use, today.AddDays(1)).Left(kid)); // neuer Tag
    Equal(null, DayUse.Load(use, today).Left(kid with { MinutesPerDay = 0 }));
    Equal(null, DayUse.Load(use, today).Left(kid with { IsChild = false }));
});

Test("Umzug: verschieben, weiter sichern, noch einmal verschieben, abbrechen, reparieren", () =>
{
    string root = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    string home = Directory.CreateDirectory(Path.Combine(root, "home")).FullName;
    // Auf GitHub gibt es ein zweites Laufwerk, dort zeigt sich, ob es wirklich darüber hinweg klappt.
    string? other = OperatingSystem.IsWindows() ? DriveInfo.GetDrives().FirstOrDefault(d => d is { DriveType: DriveType.Fixed, IsReady: true, DriveFormat: "NTFS" } && !root.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase))?.Name : null;
    string first = Directory.CreateDirectory(Path.Combine(other ?? root, "erstes ziel " + Path.GetRandomFileName())).FullName;
    string second = Directory.CreateDirectory(Path.Combine(root, "zweites")).FullName;
    var move = new AndroidMove(home);
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
    string device = Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, data = Path.Combine(device, "userdata-qemu.img.qcow2");
    string Fails(string folder)
    {
        try { move.RunAsync(folder).Wait(); return "geklappt"; }
        catch (AggregateException e) when (e.InnerException is PlayException or IOException or OperationCanceledException) { return e.InnerException.Message; }
    }
    True(Fails(first).Contains("nichts zu verschieben") && move.Place == home);

    Directory.CreateDirectory(Path.Combine(device, "snapshots"));
    Directory.CreateDirectory(sdk.Root);
    File.WriteAllText(Path.Combine(sdk.Root, "tool"), "x");
    File.WriteAllText(Path.Combine(device, "snapshots", "ram.img"), "Schnellstart");
    File.WriteAllText(Path.Combine(device, "a.lock"), "");
    File.WriteAllText(data, "Level 1");
    backups.CreateAsync(BackupKind.Manual, new DateTime(2026, 12, 1)).Wait();
    File.WriteAllText(data, "Level 2");
    True(Fails(Path.Combine(root, "fehlt")).Contains("gibt es nicht") && Fails(home).Contains("gehört Andromedock"));
    True(Fails(Directory.CreateDirectory(Path.Combine(root, "Spiele für mich")).FullName).Contains("Umlaute"));
    using (var cancelled = new CancellationTokenSource())
    {
        cancelled.Cancel();
        try { move.RunAsync(first, cancel: cancelled.Token).Wait(); throw new Exception("Abbruch erwartet"); }
        catch (AggregateException e) when (e.InnerException is OperationCanceledException) { }
        True(Directory.GetFileSystemEntries(first).Length == 0 && File.ReadAllText(data) == "Level 2" && move.Place == home);
    }

    double last = 0;
    move.RunAsync(first, new Andromedock.Tests.Direct(p => last = p)).Wait();
    Equal(1.0, last);
    Equal(Path.Combine(first, AndroidMove.FolderName), move.Place);
    True(move.IsReachable && move.HasOld);
    Equal("Level 2", File.ReadAllText(data)); // derselbe Pfad wie vorher
    Equal("Level 2", File.ReadAllText(Path.Combine(first, AndroidMove.FolderName, "avd", "andromedock-34.avd", "userdata-qemu.img.qcow2")));
    True(File.Exists(Path.Combine(device, "snapshots", "ram.img")) && Directory.Exists(Path.Combine(home, "avd.umzug-alt")));
    if (other is not null) Equal(other, AndroidMove.DriveOf(data)!.Name);
    move.CleanUp();
    True(!move.HasOld && !Directory.Exists(Path.Combine(home, "avd.umzug-alt")) && File.ReadAllText(data) == "Level 2");

    // Sichern und Zurückspielen benennen Ordner um, das muss auch hinter der Verknüpfung gehen.
    backups.CreateAsync(BackupKind.Weekly, new DateTime(2026, 12, 2)).Wait();
    backups.RestoreAsync(backups.List()[^1], new DateTime(2026, 12, 3)).Wait();
    Equal("Level 1", File.ReadAllText(data));
    Equal("3 BeforeRestore, 2 Weekly, 1 Manual", string.Join(", ", backups.List().Select(b => $"{b.Created.Day} {b.Kind}")));

    True(Fails(first).Contains("liegt schon"));
    move.RunAsync(second).Wait();
    move.CleanUp();
    True(File.ReadAllText(data) == "Level 1" && move.Place == Path.Combine(second, AndroidMove.FolderName) && !Directory.Exists(Path.Combine(first, AndroidMove.FolderName, "avd")));

    File.WriteAllLines(Path.Combine(home, "umzug-alt.txt"), [Path.Combine(second, AndroidMove.FolderName, "avd"), second, home]);
    move.CleanUp();
    True(File.ReadAllText(data) == "Level 1" && Directory.Exists(second)); // löscht nie, was in Benutzung oder fremd ist

    Directory.Move(Path.Combine(second, AndroidMove.FolderName), Path.Combine(second, "abgezogen"));
    True(!move.IsReachable);
    Directory.Move(Path.Combine(second, "abgezogen"), Path.Combine(second, AndroidMove.FolderName));
    True(move.IsReachable);

    string broken = Directory.CreateDirectory(Path.Combine(root, "halb", "avd.umzug-alt")).Parent!.FullName;
    new AndroidMove(broken).Repair();
    True(Directory.Exists(Path.Combine(broken, "avd")));
    Console.WriteLine($"          Umzug über Laufwerke hinweg: {(other is null ? "nicht geprüft, nur eins da" : $"von {Path.GetPathRoot(root)} nach {other}")}");
    if (other is not null) Directory.Delete(first, true);
    // .NET kann einen Ordner mit Junctions darin nicht am Stück löschen.
    foreach (string link in new[] { "sdk", "avd", "backups" }) Directory.Delete(Path.Combine(home, link));
});

Test("Gamepad im Menü: ein Schritt je Druck, Wiederholung nur bei Richtungen", () =>
{
    var steps = new PadSteps();
    PadButton At(long now, PadButton buttons, double x = 0, double y = 0) => steps.Read(new PadState(buttons, x, y), now);
    Equal(PadButton.None, At(0, PadButton.A)); // noch vom Öffnen gedrückt
    Equal(PadButton.None, At(10, PadButton.None));
    Equal(PadButton.A, At(20, PadButton.A));
    Equal(PadButton.None, At(5000, PadButton.A));
    Equal(PadButton.Right, At(5010, PadButton.Right));
    Equal(PadButton.None, At(5300, PadButton.Right));
    Equal(PadButton.Right, At(5410, PadButton.Right));
    Equal(PadButton.None, At(5500, PadButton.Right));
    Equal(PadButton.Right, At(5540, PadButton.Right));
    Equal(PadButton.None, At(6000, PadButton.None));
    Equal(PadButton.Left, At(6010, PadButton.None, x: -0.9, y: 0.3));
    Equal(PadButton.None, At(6020, PadButton.None, x: -0.5)); // zittert am Rand, zählt nicht neu
    Equal(PadButton.None, At(6030, PadButton.None, x: -0.7));
    Equal(PadButton.None, At(6040, PadButton.None));
    Equal(PadButton.Up, At(6050, PadButton.None, y: 0.8));
});

Test("Erster Start: der Schritt folgt aus dem, was schon da ist", () =>
{
    var pc = new PcFacts(26100, true, 31.8, 200, false, true);
    string Step(PcFacts facts, bool ready = false, bool download = true) => Guide.For(facts, ready, download) is var s ? $"{s.Step}{(s.Problem.Length > 0 ? "!" : "")}{(s.Warning.Length > 0 ? "?" : "")}" : "";
    Equal("Android", Step(pc));
    Equal("FirstGame", Step(pc, ready: true));
    Equal("Hypervisor", Step(pc with { HasHypervisor = false }, ready: true));
    Equal("Pc!", Step(pc with { HasHypervisor = false, IsVirtualizationOff = true }));
    Equal("Android", Step(pc with { IsVirtualizationOff = true })); // läuft der Hypervisor, zählt die Meldung der Firmware nicht
    Equal("Pc!", Step(pc with { FreeGb = 12 }));
    Equal("FirstGame", Step(pc with { FreeGb = 12 }, ready: true, download: false)); // schon da, braucht keinen Platz zum Laden
    Equal("Pc!", Step(pc with { WindowsBuild = 18363 }));
    Equal("Pc!", Step(pc with { Is64BitX86 = false }));
    Equal("Android?", Step(pc with { RamGb = 7.8 }));
    Equal("Pc!?", Step(pc with { RamGb = 3.9 }));
});

Test("Zwei Fenster: eigene Ports, eigener Emulator", () =>
{
    var ports = AndroidProfile.All.SelectMany(p => new[] { AndroidSdk.PortOf(p, 0), AndroidSdk.PortOf(p, 1) }).ToList();
    True(ports.Distinct().Count() == 8 && ports.All(p => p is >= 5570 and <= 5584 && p % 2 == 0));
    Equal(5580, AndroidSdk.PortOf(AndroidProfile.Android14, 0)); // wie immer
    var log = new EmulatorLog();
    Equal(null, log.ProcessId);
    log.Add(@"INFO | Advertising in: C:\Users\x\AppData\Local\Temp\avd\running\pid_4711.ini");
    Equal(4711, log.ProcessId);
    string Own(int? reported, params int[] foreign) => string.Join(" ", GameSession.Own([1, 2, 3], foreign.ToHashSet(), reported));
    Equal("2", Own(2, 1));
    Equal("2 3", Own(null, 1)); // noch nicht gemeldet: nur die, die vorher schon liefen, gehören nebenan
    Equal("2 3", Own(99, 1));
});

Test("Dateien: Liste lesen, Namen für Windows, nichts überschreiben", () =>
{
    var files = AndroidFiles.Parse("100 1766500000 /sdcard/Download/alt.txt\r\n3000000 1766600000 /sdcard/DCIM/Camera/Bild mit  Lücke & 'x' (1).jpg\n5 1766600001 /sdcard/Pictures/.thumbnails/1.jpg\nfind: kaputt\n9 9 /data/geheim\n-1 x /sdcard/y\n7 99999999999999 /sdcard/Download/zeit\nok\n");
    Equal("Bild mit  Lücke & 'x' (1).jpg | alt.txt", string.Join(" | ", files.Select(f => f.Name))); // neueste zuerst, Fremdes und Verstecktes fehlt
    Equal(3000000L, files[0].Bytes);
    string Windows(string name) => new AndroidFile($"/sdcard/Download/{name}", 1, default).WindowsName;
    Equal("a_b_c_.txt", Windows("a:b\\c?.txt"));
    Equal("_CON.txt", Windows("CON.txt"));
    Equal("_com1", Windows("com1"));
    Equal("Datei", Windows("..."));
    Equal("console.txt", Windows("console.txt"));
    var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Bild.png", "bild (2).png", ".x" };
    Equal("Bild (3).png neu.png", $"{AndroidFiles.FreeName("Bild.png", taken)} {AndroidFiles.FreeName("neu.png", taken)}");
});

Test("Kompatibilität: melden, annehmen, zusammenfassen, Fremdes abweisen", () =>
{
    var today = new DateOnly(2026, 12, 24);
    var report = new GameReport("com.ea.game.pvz2_row", "PvZ™ 2", GameResult.Good, 34, "NVIDIA", "0.22.0", "Mit \"Fast\"\nflüssig ```", new DateOnly(2020, 1, 1), "gefälscht");
    string Body(GameReport r) => Uri.UnescapeDataString(r.SubmissionLink().Split("&body=")[1]);
    string list = GameReport.Accept("[]", Body(report), "alex", today)!;
    var entry = GameReport.ReadList(list).Single();
    Equal(report with { Note = "Mit \"Fast\" flüssig '''", Author = "alex", Date = today }, entry); // Name und Tag kommen nie vom Einsender
    list = GameReport.Accept(list, Body(report with { Result = GameResult.Limited, Note = "" }), "kim", today)!;
    list = GameReport.Accept(list, Body(report with { ApiLevel = 36, Result = GameResult.Broken, Note = "Stürzt ab", Graphics = "AMD" }), "kim", today)!;
    Equal(3, GameReport.ReadList(list).Count);
    Equal("Erfahrungen anderer:\nAndroid 14: 1× läuft gut, 1× mit Einschränkungen\n  » Mit \"Fast\" flüssig ''' « (alex, NVIDIA)\nAndroid 16: 1× läuft nicht\n  » Stürzt ab « (kim, AMD)", GameReport.Describe(GameReport.ReadList(list), report.Package));
    Equal("", GameReport.Describe(GameReport.ReadList(list), "a.b"));
    list = GameReport.Accept(list, Body(report with { Note = "Neu" }), "alex", today.AddDays(1))!;
    True(GameReport.ReadList(list) is { Count: 3 } all && all.Single(r => r.Author == "alex").Note == "Neu");

    foreach (var bad in new[] { report with { Package = "../x" }, report with { ApiLevel = 99 }, report with { Result = (GameResult)7 } }) Equal(null, GameReport.Accept("[]", Body(bad), "alex", today));
    True(GameReport.Accept("[]", "ohne Block", "alex", today) is null && GameReport.Accept("[]", Body(report), "a b", today) is null);
    Equal("", GameReport.ReadList(GameReport.Accept("[]", Body(report with { Graphics = "Seriennummer 123" }), "alex", today)!).Single().Graphics);
    Equal(0, GameReport.ReadList("404: Not Found").Count);
    True(GameReport.ReadList($"[null, 5, {{}}, {list.Trim()[1..]}").Count == 3);
    Equal("NVIDIA AMD Intel ", string.Join(" ", new[] { "Intel i9, NVIDIA GeForce RTX 3090", "AMD Ryzen 5, Radeon Graphics", "Intel(R) UHD Graphics", "Qualcomm Adreno" }.Select(GameReport.MakerOf)));
    True((report with { Note = new string('ü', 500), Game = new string('ß', 200) }).SubmissionLink().Length < 7500);
});

Test("Belegungen teilen: Datei, Einsendung, Liste, Fremdes abweisen", () =>
{
    string Fails(string text)
    {
        try { SharedControls.Read(text); return "gelesen"; }
        catch (InvalidDataException e) { return e.Message; }
    }
    var shared = new SharedControls("com.ea.game.pvz2_row", "PvZ™ 2: \"Es\" / <b>\u202E\n```",
        [new("Key:49", 1 / 3.0, 0.5), new("Stick:Pad", 0.2, 0.8) { Kind = BindingKind.Stick, ToX = 0.3, ToY = 0.8 }]);
    var read = SharedControls.Read(shared.Write());
    Equal("PvZ™ 2: \"Es\" / <b> '''", read.Game);
    True(read.Bindings.SequenceEqual([shared.Bindings[0] with { X = 0.3333 }, shared.Bindings[1]]) && read.Package == shared.Package);
    Equal("PvZ 2 Es  b.andromap", shared.FileName);
    string link = shared.SubmissionLink()!;
    True(link.StartsWith("https://github.com/itmkoeln/Andromedock/issues/new?title=Belegung", StringComparison.Ordinal));
    string body = Uri.UnescapeDataString(link[(link.IndexOf("&body=", StringComparison.Ordinal) + 6)..]);
    var sent = SharedControls.FromSubmission(body.Replace("\n", "\r\n"), "itmkoeln");
    True(sent.Author == "itmkoeln" && sent.Bindings.SequenceEqual(read.Bindings));
    True((shared with { Bindings = [.. Enumerable.Range(1, 40).Select(i => new TouchBinding($"Key:{i}", 0.1234, 0.5678) { Kind = BindingKind.Swipe, ToX = 0.4321, ToY = 0.8765 })] }).SubmissionLink() is null or { Length: <= 7500 });

    string list = SharedControls.AddToList(SharedControls.AddToList("[]", sent), sent with { Author = "andere", Game = "Zwei" });
    list = SharedControls.AddToList(list, sent with { Game = "Neu" }); // ersetzt die eigene ältere
    Equal("Zwei andere, Neu itmkoeln", string.Join(", ", SharedControls.ReadList(list).Select(e => $"{e.Game} {e.Author}")));
    Equal(1, SharedControls.ReadList($"[{{}}, 5, {shared.Write()}]").Count);
    Equal(0, SharedControls.ReadList("404: Not Found").Count);

    const string foreign = "Das ist keine Belegung von Andromedock.";
    foreach (string text in new[] { "", "[]", "{}", "PK", """{"Format":"andromedock-belegung"}""", """{"Format":"andromedock-belegung","Version":"1"}""" }) Equal(foreign, Fails(text));
    True(Fails(shared.Write().Replace("\"Version\": 1", "\"Version\": 2")).Contains("neueren Version"));
    True(Fails((shared with { Package = "../x" }).Write()).Contains("beschädigt") && Fails((shared with { Bindings = [] }).Write()).Contains("beschädigt"));
    foreach (var (text, author) in new[] { ("ohne Block", "a"), (body, "a b"), (body, "../x"), (body, "") })
    {
        try { SharedControls.FromSubmission(text, author); throw new Exception("Fehler erwartet"); }
        catch (InvalidDataException) { }
    }
});

Test("Englisch: jeder Text ist übersetzt, die Platzhalter stimmen, nichts ist überflüssig", () =>
{
    Texts.Use(LanguageChoice.English);
    try
    {
        Equal("Android is closed.", Texts.T("Android ist beendet."));
        Equal("Downloading Android 14… 1.5 of 2 MB", Texts.F($"{"Android 14"} wird geladen… {1.5} von {2} MB"));
        Equal("Recommended: Android 16", AppSummary.From(App(), 32).Verdict);
        Equal("Standard", AppSummary.From(App(), 32).Profiles[0].Role);
    }
    finally { Texts.Use(LanguageChoice.German); }
    Equal("Android 14 wird geladen… 1,5 von 2 MB", Texts.F($"{"Android 14"} wird geladen… {1.5} von {2} MB"));

    static string Holes(string text) => string.Join(' ', System.Text.RegularExpressions.Regex.Matches(text, @"\{\d[^}]*\}").Select(m => m.Value).Order());
    foreach (var (german, english) in English.Texts) Equal($"{german}: {Holes(german)}", $"{german}: {Holes(english)}");

    if (Andromedock.Tests.SourceTexts.Root is not { } root) return;
    var literals = Andromedock.Tests.SourceTexts.Files(root, "*.cs").Where(f => Path.GetFileName(f) != "English.cs").SelectMany(Andromedock.Tests.SourceTexts.Read).ToList();
    var xaml = Andromedock.Tests.SourceTexts.Files(root, "*.xaml").SelectMany(Andromedock.Tests.SourceTexts.ReadXaml).ToList();
    var roles = AndroidProfile.All.Select(p => p.Role).ToList();
    var used = literals.Where(l => l.Wrapped).Select(l => l.Text).Concat(xaml).Concat(roles).ToHashSet();
    True(used.Count > 250);
    Equal("", string.Join(" | ", used.Where(t => !English.Texts.ContainsKey(t))));
    Equal("", string.Join(" | ", English.Texts.Keys.Where(t => !used.Contains(t))));
    Equal("", string.Join(" | ", literals.Where(l => !l.Wrapped && !l.Raw && Andromedock.Tests.SourceTexts.LooksGerman(l.Text) && !roles.Contains(l.Text)).Select(l => $"{l.File}: {l.Text}")));
    foreach (string file in Andromedock.Tests.SourceTexts.Files(root, "*.xaml"))
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), @"\b(?:Text|Content|ToolTip|Title|Name)=""([^""{]+)"""))
            if (Andromedock.Tests.SourceTexts.LooksGerman(m.Groups[1].Value)) throw new Exception($"{Path.GetFileName(file)}: {m.Groups[1].Value}");
});

Test("PlayStation-Gamepads: USB und Bluetooth, Sticks, Steuerkreuz, Schultertasten", () =>
{
    const int ds4 = 0x09CC, ds5 = 0x0CE6;
    True(PlayStationPad.IsSupported(0x054C, ds4) && PlayStationPad.IsSupported(0x054C, ds5) && !PlayStationPad.IsSupported(0x045E, ds4) && !PlayStationPad.IsSupported(0x054C, 1));
    static byte[] Report(int length, params (int At, byte Value)[] values) { var r = new byte[length]; foreach (var (at, value) in values) r[at] = value; return r; }

    // DualShock 4 per USB: Kreuz, Steuerkreuz rechts oben, L1, Options, R2 halb, Stick ganz rechts.
    var state = PlayStationPad.Parse(Report(64, (0, 1), (1, 255), (2, 128), (5, 0x21), (6, 0x21), (9, 128)), ds4, 64)!.Value;
    Equal(PadButton.A | PadButton.Up | PadButton.Right | PadButton.LB | PadButton.Menu | PadButton.RT, state.Buttons);
    True(state.X == 1 && state.Y == 0);
    // Dieselbe Eingabe in den übrigen Fassungen.
    foreach (var (report, product, length) in new[]
    {
        (Report(78, (0, 0x11), (3, 255), (4, 128), (7, 0x21), (8, 0x21), (11, 128)), ds4, 547), // DualShock 4, Bluetooth lang
        (Report(10, (0, 1), (1, 255), (2, 128), (5, 0x21), (6, 0x21), (9, 128)), ds5, 78),      // DualSense, Bluetooth kurz
        (Report(64, (0, 1), (1, 255), (2, 128), (6, 128), (8, 0x21), (9, 0x21)), ds5, 64),      // DualSense, USB
        (Report(78, (0, 0x31), (2, 255), (3, 128), (7, 128), (9, 0x21), (10, 0x21)), ds5, 78),  // DualSense, Bluetooth lang
    }) Equal(state, PlayStationPad.Parse(report, product, length)!.Value);

    Equal(PadButton.None, PlayStationPad.Parse(Report(64, (0, 1), (1, 128), (2, 0), (5, 8)), ds4, 64)!.Value.Buttons);
    Equal(1.0, PlayStationPad.Parse(Report(64, (0, 1), (1, 128), (2, 0), (5, 8)), ds4, 64)!.Value.Y); // oben ist positiv
    True(PlayStationPad.Parse(Report(64, (0, 2)), ds4, 64) is null && PlayStationPad.Parse(Report(5, (0, 1)), ds4, 64) is null && PlayStationPad.Parse([], ds5, 64) is null);
});

Test("Zurückspielen, wenn Android und Sicherungen auf verschiedenen Laufwerken liegen", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    string? other = SecondDrive(home);
    string away = Directory.CreateDirectory(Path.Combine(other ?? home, "umzug-" + Path.GetRandomFileName())).FullName;
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    string device = Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, data = Path.Combine(device, "userdata-qemu.img.qcow2");
    Directory.CreateDirectory(device);
    File.WriteAllText(data, "Level 1");
    // Noch keine Sicherung: Der Ordner muss trotzdem mit umziehen.
    new AndroidMove(home).RunAsync(away).Wait();
    string link = Path.Combine(home, "backups");
    True(new DirectoryInfo(link).LinkTarget is not null);

    // So sah es nach einem Umzug mit einer älteren Version aus.
    Directory.Delete(link);
    var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
    var first = backups.CreateAsync(BackupKind.Manual, new DateTime(2026, 12, 1)).Result;
    File.WriteAllText(data, "Level 2");
    using (var cancelled = new CancellationTokenSource())
    {
        cancelled.Cancel();
        try { backups.RestoreAsync(first, new DateTime(2026, 12, 2), cancel: cancelled.Token).Wait(); throw new Exception("Abbruch erwartet"); }
        catch (AggregateException e) when (e.InnerException is OperationCanceledException) { }
        True(File.ReadAllText(data) == "Level 2" && backups.List().Count == 1);
    }
    backups.RestoreAsync(first, new DateTime(2026, 12, 3)).Wait();
    Equal("Level 1", File.ReadAllText(data));
    True(backups.List()[0] is { Kind: BackupKind.BeforeRestore } before && File.ReadAllText(Path.Combine(before.Folder, "userdata-qemu.img.qcow2")) == "Level 2");
    Equal(1, Directory.GetDirectories(sdk.AvdHome).Length); // keine Reste neben dem Gerät
    True(!File.Exists(Path.Combine(device, "sicherung.json")));
    Console.WriteLine($"          {(other is null ? "nur ein Laufwerk da" : $"über Laufwerke hinweg, {other}")}");
    foreach (string part in new[] { "sdk", "avd" }) Directory.Delete(Path.Combine(home, part));
    Directory.Delete(away, true);
});

Test("Umzug: der alte Stand bleibt bis zum ersten Start am neuen Ort", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, places = Directory.CreateDirectory(home + "-ziele").FullName;
    string Place(string name) => Directory.CreateDirectory(Path.Combine(places, name)).FullName;
    Directory.CreateDirectory(Path.Combine(home, "avd"));
    File.WriteAllText(Path.Combine(home, "avd", "stand"), "alt");
    var move = new AndroidMove(home);
    move.RunAsync(Place("eins")).Wait();
    string aside = Path.Combine(home, "avd.umzug-alt"), one = Path.Combine(places, "eins", AndroidMove.FolderName, "avd");
    try { move.RunAsync(Place("zwei"), cancel: new CancellationToken(true)).Wait(); throw new Exception("Abbruch erwartet"); }
    catch (AggregateException e) when (e.InnerException is OperationCanceledException) { }
    True(Directory.Exists(aside) && move.HasOld);
    move.RunAsync(Place("drei")).Wait();
    True(Directory.Exists(aside) && Directory.Exists(one));
    move.CleanUp();
    True(!Directory.Exists(aside) && !Directory.Exists(one) && !move.HasOld);
    Equal("alt", File.ReadAllText(Path.Combine(home, "avd", "stand")));
    foreach (string part in new[] { "sdk", "avd", "backups" }) Directory.Delete(Path.Combine(home, part));
});

Test("Sicherungen: alte Stände häufen sich nicht, Löschen verschweigt kein fehlendes Laufwerk", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, other = Directory.CreateDirectory(Path.Combine(home, "usb")).FullName;
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    string device = Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, data = Path.Combine(device, "userdata-qemu.img.qcow2");
    Directory.CreateDirectory(device);
    File.WriteAllText(data, "x");
    foreach (string? target in new[] { other, null })
    {
        var backups = new DeviceBackup(sdk, AndroidProfile.Android14, target);
        var day = new DateTime(2026, 12, target is null ? 20 : 1);
        var source = backups.CreateAsync(BackupKind.Manual, day).Result;
        for (int i = 1; i <= 5; i++) backups.RestoreAsync(source, day.AddDays(i)).Wait();
        Equal(2, backups.List().Count(b => b.Kind == BackupKind.BeforeRestore));
        True(backups.List().Any(b => b.Folder == source.Folder));
    }
    var away = new DeviceBackup(sdk, AndroidProfile.Android14, other);
    Directory.Move(other, other + "-weg");
    try { away.DeleteEverything(); throw new Exception("Fehler erwartet"); }
    catch (PlayException e) when (e.Message.Contains("Google-Anmeldung")) { }
    True(File.Exists(data)); // noch nichts gelöscht
    Directory.Move(other + "-weg", other);
    away.DeleteEverything();
    True(!Directory.Exists(device) && away.List().Count == 0);

    // Nach einem Absturz mitten im Tausch
    Directory.CreateDirectory(device);
    Directory.CreateDirectory(device + ".neu");
    Directory.CreateDirectory(device + ".alt");
    away.Repair();
    Equal(1, Directory.GetDirectories(sdk.AvdHome).Length);
});

Test("Zurückspielen verdrängt keine eigene Sicherung, ein leeres Profil lässt sich entfernen", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"), "mia");
    var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
    backups.DeleteEverything(); // es gibt noch gar nichts
    string device = Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!;
    Directory.CreateDirectory(device);
    File.WriteAllText(Path.Combine(device, "userdata-qemu.img.qcow2"), "x");
    var day = new DateTime(2026, 12, 1);
    var own = backups.CreateAsync(BackupKind.Manual, day).Result;
    var weekly = backups.CreateAsync(BackupKind.Weekly, day.AddDays(1)).Result;
    backups.RestoreAsync(own, day.AddDays(2)).Wait();
    backups.RestoreAsync(weekly, day.AddDays(3)).Wait();
    backups.CreateAsync(BackupKind.Weekly, day.AddDays(8)).Wait();
    Equal("9 Weekly, 4 BeforeRestore, 3 BeforeRestore, 2 Weekly, 1 Manual", string.Join(", ", backups.List().Select(b => $"{b.Created.Day} {b.Kind}")));
});

Test("Kinderschutz: im Zweifel bleibt er an", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, path = Path.Combine(home, "people.json");
    True(People.TryUpdate(path, p => p.WithPin("4711").With(new Person("mia", "Mia", true, 90)).With(new Person("papa", "Papa"))));
    string good = File.ReadAllText(path);
    foreach (var (part, broken, minutes) in new[]
    {
        ("\"IsChild\": true", "\"IsChild\": \"ja\"", 90), ("\"IsChild\": true", "\"IsChild\": null", 90), ("\"IsChild\": true", "\"IsChild\": {\"a\":[1]}", 90),
        ("\"MinutesPerDay\": 90", "\"MinutesPerDay\": \"90x\"", 60), ("\"MinutesPerDay\": 90", "\"MinutesPerDay\": [0]", 60), ("\"MinutesPerDay\": 90", "\"MinutesPerDay\": -1", 60),
        ("\"MinutesPerDay\": 90", "\"MinutesPerDay\": 99999", 720), ("\"MinutesPerDay\": 90", "\"MinutesPerDay\": 0", 0),
    })
    {
        True(good.Contains(part));
        File.WriteAllText(path, good.Replace(part, broken));
        var people = People.Load(path);
        True(people.Find("mia") is { IsChild: true, Name: "Mia" } mia && mia.MinutesPerDay == minutes);
        True(people.Find("papa") is { IsChild: false, MinutesPerDay: 0 } && !people.Find("").IsChild && people.All.Length == 3);
    }

    // Die ganze Datei ist unbrauchbar: Es gilt die letzte lesbare.
    File.WriteAllText(path, good);
    _ = People.Load(path);
    foreach (string rubbish in new[] { "", good[..^20], new string('\0', 200) })
    {
        File.WriteAllText(path, rubbish);
        True(People.Load(path) is { HasChildren: true, All.Length: 3 } saved && saved.Matches("4711"));
        True(People.TryUpdate(path, p => p.With(new Person("neu", "Neu"))) && People.Load(path) is { HasChildren: true, All.Length: 4 });
        True(People.TryUpdate(path, p => p.Without("neu")));
    }
    // Wer die Datei löscht, fängt wie bisher von vorn an.
    File.Delete(path);
    True(People.Load(path) is { HasChildren: false, HasPin: false });
});

Test("Kiosk: ein Spiel mit AndroidLauncher ist nicht der Startbildschirm", () =>
{
    True(!AdbClient.IsAtHome("  mCurrentFocus=Window{1a u0 com.spiel.a/com.spiel.a.AndroidLauncher}", "com.spiel.a"));
    True(!AdbClient.IsAtHome("mCurrentFocus=Window{1a u0 de.launcher.spiel/.Main}", "de.launcher.spiel"));
    True(!AdbClient.IsAtHome("mCurrentFocus=Window{1a u0 NotificationShade}", "com.spiel.a") && !AdbClient.IsAtHome("mCurrentFocus=null", "com.spiel.a"));
    True(AdbClient.IsAtHome("mCurrentFocus=Window{1a u0 com.google.android.apps.nexuslauncher/.NexusLauncherActivity}", "com.spiel.a"));
    True(AdbClient.IsAtHome("mCurrentFocus=null\n  mCurrentFocus=Window{1a u0 com.android.launcher3/.Launcher}", "com.spiel.a"));
});

Test("Beschädigte Dateien: nur der kaputte Wert geht verloren, sonst bleibt eine Kopie", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, path = Path.Combine(home, "people.json");
    True(People.TryUpdate(path, p => p.WithPin("4711").With(new Person("mia", "Mia", true, 60)).With(new Person("papa", "Papa"))));
    string good = File.ReadAllText(path);
    foreach (string change in new[] { "\"MinutesPerDay\": 60|\"MinutesPerDay\": 60.5", "\"Name\": \"Mia\"|\"Name\": 7", "\"MinutesPerDay\": 60|\"MinutesPerDay\": -3", $"\"Name\": \"Mia\"|\"Name\": \"{new string('x', 99)}\"" })
    {
        string[] parts = change.Split('|');
        True(good.Contains(parts[0]));
        File.WriteAllText(path, good.Replace(parts[0], parts[1]));
        True(People.TryUpdate(path, p => p));
        var people = People.Load(path);
        Equal("|mia|papa", string.Join("|", people.All.Select(p => p.Id)));
        True(people.Find("mia") is { IsChild: true, Name.Length: > 0 and <= 30 } && people.Matches("4711"));
    }
    File.WriteAllText(path, good[..^20]);
    True(People.TryUpdate(path, p => p) && File.ReadAllText(path + ".defekt") == good[..^20]);

    var controls = new ControlStore(home);
    File.WriteAllText(Path.Combine(home, "a.b.json"), "[{\"Neu\":");
    True(controls.TrySave("a.b", controls.Load("a.b")) && File.Exists(Path.Combine(home, "a.b.json.defekt")));
});

Test("Einstellungen aus zwei Fenstern zugleich: keine geht verloren", () =>
{
    string path = Path.Combine(temp, Path.GetRandomFileName(), "settings.json");
    int failed = 0;
    Task.WaitAll([.. Enumerable.Range(0, 2).Select(window => Task.Run(() =>
    {
        for (int i = 1; i <= 150; i++)
            if (!AppSettings.TryUpdate(path, s => window == 0 ? s with { LastAndroid = s.LastAndroid + 1 } : s with { DismissedNotices = s.DismissedNotices + "x" })) Interlocked.Increment(ref failed);
    }))]);
    var end = AppSettings.Load(path);
    Equal("0 150 150", $"{failed} {end.LastAndroid - new AppSettings().LastAndroid} {end.DismissedNotices.Length}");
});

Test("Unerwartete Fehler: gemerkt, begrenzt, die letzten im Bericht", () =>
{
    string path = Path.Combine(temp, "fehler.txt");
    Equal("", ErrorLog.Describe(path));
    for (int i = 1; i <= 8; i++) ErrorLog.Add(path, "1.0", new DateTime(2026, 12, 24, 18, i, 0), new InvalidOperationException($"Nummer {i} " + new string('x', i == 7 ? 9000 : 1)));
    string text = ErrorLog.Describe(path);
    True(text.StartsWith("2026-12-24 18:07 Andromedock 1.0\n") && text.Contains("Nummer 8") && !text.Contains("Nummer 6") && text.Length < 5000);
    Equal(5, File.ReadAllText(path).Split("----").Length);
});

Test("Sicherung auf ein anderes Laufwerk", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, other = Path.Combine(home, "usb");
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    string data = Path.Combine(Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, "userdata-qemu.img.qcow2");
    Directory.CreateDirectory(Path.GetDirectoryName(data)!);
    File.WriteAllText(data, "Level 1");
    var now = new DateTime(2026, 12, 23, 14, 30, 0);
    var local = new DeviceBackup(sdk, AndroidProfile.Android14);
    var away = new DeviceBackup(sdk, AndroidProfile.Android14, other);
    local.CreateAsync(BackupKind.Manual, now).Wait();
    try { away.CreateAsync(BackupKind.Manual, now).Wait(); throw new Exception("Fehler erwartet"); }
    catch (AggregateException e) when (e.InnerException is PlayException p && p.Message.Contains("nicht da")) { }

    Directory.CreateDirectory(other);
    for (int day = 1; day <= 4; day++) away.CreateAsync(BackupKind.Manual, now.AddDays(day)).Wait();
    Equal("27, 26, 25, 23", string.Join(", ", away.List().Select(b => b.Created.Day))); // drei auf dem anderen Laufwerk, die alte bleibt
    True(away.List()[0].Folder.StartsWith(other) && !away.IsWeeklyDue(now.AddDays(5)));
    File.WriteAllText(data, "Level 9");
    away.RestoreAsync(away.List()[0], now.AddDays(5)).Wait();
    Equal("Level 1", File.ReadAllText(data));
    True(away.List()[0] is { Kind: BackupKind.BeforeRestore } before && before.Folder.StartsWith(local.Home));
    Directory.Delete(other, true);
    Equal(2, away.List().Count); // Laufwerk abgezogen: Die übrigen sind noch da
});

Test("Fehler melden: Adresse, Kürzung, nichts Persönliches", () =>
{
    string link = ProblemReport.LinkFor("Bild schwarz & leer\nseit gestern", "Andromedock 1\n@jemand ```");
    True(link.StartsWith("https://github.com/itmkoeln/Andromedock-Releases/issues/new?title=Bild%20schwarz%20%26%20leer&body="));
    Equal("Bild schwarz & leer\nseit gestern\n\n```\nAndromedock 1\n@jemand \'\'\'\n```\n", Uri.UnescapeDataString(link.Split("&body=")[1]));
    string lange = ProblemReport.LinkFor(new string('ä', 200), string.Join('\n', Enumerable.Range(1, 900).Select(i => $"Zeile {i}")));
    True(lange.Length <= 7000 && Uri.UnescapeDataString(lange).Contains("Zeile 1\n") && Uri.UnescapeDataString(lange).Contains("[gekürzt"));
    Equal(@"C:\Users\<Benutzer>\x auf <PC>", ProblemReport.Anonymize(@"C:\Users\itm\x auf GAMER-PC", "ITM", "Gamer-PC"));
    Equal("Kopfhörer", ProblemReport.DeviceKind("Kopfhörer (Ohrhörer von Alex #2)"));
    Equal("Lautsprecher", ProblemReport.DeviceKind("Lautsprecher"));
});

Test("Hinweis des Entwicklers: Versionen, Bestätigung, nur eigene Adressen", () =>
{
    const string json = """
        [ // Kommentare sind erlaubt
          { "id": "a", "from": "0.9.0", "to": "0.15.0", "de": "Bitte aktualisieren.", "en": "Please update.", "link": "https://github.com/itmkoeln/Andromedock-Releases/releases" },
          { "id": "b", "de": "Für alle", "en": "For everyone", "link": "https://example.com/boese" },
          { "id": "", "de": "x", "en": "x" }, null,
        ]
        """;
    Equal("a", Notice.Select(json, "0.12.1", [])!.Id);
    Equal("a", Notice.Select(json, "0.15.0-preview.2", [])!.Id);
    True(Notice.Select(json, "0.12.1", [])!.Link is not null);
    True(Notice.Select(json, "0.16.0", []) is { Id: "b", Link: null, Text: "Für alle" }); // fremde Adresse fällt weg
    True(Notice.Select(json, "0.12.1", ["a", "b"]) is null);
    True(Notice.Select("404: Not Found", "0.1.0", []) is null && Notice.Select("null", "0.1.0", []) is null && Notice.Select("[{\"id\":\"x\"}]", "0.1.0", []) is null);
});

Test("Sicherung vor einem Update: nur bei Änderungen, zählt extra", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
    True(!backups.HasChanged);
    string data = Path.Combine(Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, "userdata-qemu.img.qcow2");
    Directory.CreateDirectory(Path.GetDirectoryName(data)!);
    File.WriteAllText(data, "x");
    var now = new DateTime(2026, 12, 1, 12, 0, 0);
    for (int day = 0; day < 6; day++)
    {
        File.SetLastWriteTime(data, now.AddDays(day));
        True(backups.HasChanged);
        backups.CreateAsync(day % 2 == 0 ? BackupKind.Weekly : BackupKind.BeforeUpdate, now.AddDays(day).AddHours(1)).Wait();
        True(!backups.HasChanged);
    }
    Equal("6 BeforeUpdate, 5 Weekly, 3 Weekly, 1 Weekly", string.Join(", ", backups.List().Select(b => $"{b.Created.Day} {b.Kind}")));
});

Test("Einstellungen je Spiel und Spielzeit", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, path = Path.Combine(home, "settings.json");
    var options = new PlayOptions { Resolution = RenderResolution.Uhd, Supersampling = Supersampling.X15, MatchRefreshRate = true, Sound = SoundOutput.WinAudio, Upscale = true, Kiosk = true, RamGb = 6, Cores = 4 };
    Equal(options, new AppSettings().With(options).Options); // kein Wert geht zwischen beiden verloren
    True(new AppSettings { Fullscreen = true }.With(options).TrySave(path));
    True(AppSettings.Load(path) is { Fullscreen: true } loaded && loaded.Options == options);

    var games = new GameStore(Path.Combine(home, "games"));
    Equal(new GameData(), games.Load("a.b"));
    True(!games.TryUpdate("../boese", g => g));
    True(games.TryUpdate("a.b", g => g with { Options = options }) && games.TryUpdate("a.b", g => g with { PlayedSeconds = g.PlayedSeconds + 90 }));
    Equal(new GameData(options, 90), games.Load("a.b"));
    Equal(null, games.Load("a.c").Options);
    string file = Path.Combine(home, "games", "a.b.json");
    File.WriteAllText(file, """{ "Options": { "Sound": "Kino", "Resolution": "Qhd", "Neu": 1 }, "PlayedSeconds": 7300, "Mehr": 2 }""");
    True(games.TryUpdate("a.b", g => g with { PlayedSeconds = 7320 }));
    True(games.Load("a.b") is { Options: { Resolution: RenderResolution.Qhd, Sound: SoundOutput.Standard, Unknown.Count: 1 }, Unknown.Count: 1 });
    File.WriteAllText(file, """{ "Options": { "Cores": 8 }, "PlayedSeconds": 7320 }"""); // bis 0.30.0 wählbar
    File.WriteAllText(path, """{ "Cores": 8 }""");
    True(games.Load("a.b").Options is { Cores: 6 } && AppSettings.Load(path).Cores == 6);
    Equal("2 Std. 2 Min.", games.Load("a.b").Played);
    Equal("59 Min.", new GameData(null, 3599).Played);
    Equal("", new GameData(null, 59).Played);
    Equal("", new GameData(null, double.NaN).Played);

    (int, int) Plan(int ram, int cores, double host, int logical) => HardwarePlan.For(2048, AppOrientation.Any, host, logical, RenderSettings.Default with { RamMb = ram, Cores = cores }) is var p ? (p.RamMb, p.Cores) : default;
    Equal((6144, 6), Plan(6144, 8, 191.7, 24)); // der Emulator nimmt höchstens 6
    Equal((4096, 4), Plan(8192, 8, 7.8, 4)); // nie mehr als die Hälfte des PCs
    Equal((8192, 6), Plan(0, 0, 191.7, 24));
});

Test("Dateiformate: Dateien aller veröffentlichten Versionen lesen und zurückspielen", () =>
{
    string[] versions = [.. Directory.GetDirectories(Path.Combine(AppContext.BaseDirectory, "Formate")).Order()];
    True(versions.Length >= 8);
    foreach (string old in versions)
    {
        var version = Version.Parse(Path.GetFileName(old));
        var settings = AppSettings.Load(Path.Combine(old, "settings.json"));
        True(settings is { Theme: ThemeChoice.Dark, Supersampling: Supersampling.X2, OwnWindow: false, Fullscreen: true, Kiosk: true,
            WeeklyBackup: false, Sound: SoundOutput.WinAudio, MatchRefreshRate: true, Unknown: null });
        Equal(version < new Version(0, 14) ? RenderResolution.Uhd : RenderResolution.Fhd, settings.Resolution);
        Equal(version < new Version(0, 13) ? null : "wert-BackupFolder", settings.BackupFolder);
        var entry = new LibraryStore(Path.Combine(old, "library")).Find("com.ea.game.pvz2_row")!;
        True(entry is { ApiLevel: 34, App: { Label: "PvZ™ 2 \"ü\"", VersionCode: 1281, Orientation: AppOrientation.Landscape, Icon.Length: 3 } });
        Equal(new DateTime(2026, 12, 20, 18, 0, 0, DateTimeKind.Utc), entry.LastPlayed);
        True(entry.ShortcutPath!.EndsWith("PvZ.lnk", StringComparison.Ordinal));
        if (version >= new Version(0, 10))
            Equal("Key:32 0,5 0,25, Pad:A 1 0", string.Join(", ", new ControlStore(Path.Combine(old, "controls")).Load("com.ea.game.pvz2_row").Select(b => FormattableString.Invariant($"{b.Input} {b.X} {b.Y}").Replace('.', ','))));

        string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
        var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
        var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
        foreach (string source in Directory.GetDirectories(Path.Combine(old, "backups")))
        {
            string copy = Directory.CreateDirectory(Path.Combine(backups.Home, Path.GetFileName(source))).FullName;
            foreach (string file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        }
        var list = backups.List();
        Equal(Directory.GetDirectories(backups.Home).Length, list.Count);
        True(list.Select(b => b.Kind).ToHashSet().IsSupersetOf([BackupKind.Manual, BackupKind.Weekly, BackupKind.BeforeRestore]));
        foreach (var backup in list)
        {
            string content = File.ReadAllText(Path.Combine(backup.Folder, "userdata-qemu.img.qcow2"));
            backups.RestoreAsync(backup, DateTime.Now).Wait();
            Equal(content, File.ReadAllText(Path.Combine(Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, "userdata-qemu.img.qcow2")));
        }
    }
});

Test("Dateiformate: Dateien einer neueren Version nach dem Weg zurück", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName, path = Path.Combine(home, "settings.json");
    File.WriteAllText(path, """{ "Theme": "Neon", "Resolution": "Uhd", "Kiosk": "vielleicht", "BackupFolder": "D:\\", "Neu": { "a": [1, 2] } }""");
    True(AppSettings.Load(path) is { Theme: ThemeChoice.System, Resolution: RenderResolution.Uhd, Kiosk: false, BackupFolder: "D:\\" });
    True(AppSettings.TryUpdate(path, s => s with { Fullscreen = true }));
    True(AppSettings.Load(path) is { Fullscreen: true, BackupFolder: "D:\\" } later && later.Unknown!["Neu"].GetProperty("a").GetArrayLength() == 2);
    if (OperatingSystem.IsWindows())
    {
        string before = File.ReadAllText(path);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) True(!AppSettings.TryUpdate(path, s => s with { Fullscreen = false }));
        Equal(before, File.ReadAllText(path)); // gesperrt heißt nicht leer
    }

    var library = new LibraryStore(Path.Combine(home, "library"));
    True(library.TrySave(new LibraryEntry(App(), 34, DateTime.UtcNow)));
    string file = Directory.GetFiles(Path.Combine(home, "library"), "*.json")[0];
    File.WriteAllText(file, File.ReadAllText(file).Replace("\"ApiLevel\":34", "\"ApiLevel\":34,\"Spielzeit\":99"));
    True(library.TrySave(library.Load()[0] with { LastPlayed = DateTime.UtcNow }));
    Equal(99, library.Load()[0].Unknown!["Spielzeit"].GetInt32());

    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
    foreach (var (name, info) in new[]
    {
        ("2026-12-01 10-00-00", """{"Created":"2026-12-01T10:00:00","Bytes":5,"Kind":"BeforeMove","Neu":1}"""),
        ("2026-12-02 10-00-00", ""), ("2026-12-03 10-00-00 (2)", "null"), ("2026-12-04 10-00-00.unfertig", ""), ("Eigener Ordner", ""),
    })
    {
        string folder = Directory.CreateDirectory(Path.Combine(backups.Home, name)).FullName;
        File.WriteAllText(Path.Combine(folder, "userdata-qemu.img.qcow2"), "Stand");
        if (info.Length > 0) File.WriteAllText(Path.Combine(folder, "sicherung.json"), info);
    }
    Equal("3 Manual, 2 Manual, 1 Manual", string.Join(", ", backups.List().Select(b => $"{b.Created.Day} {b.Kind}")));
});

Test("Sicherung: anlegen, zurückspielen, aufräumen, unterbrochenen Tausch beenden", () =>
{
    string home = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var sdk = new AndroidSdk(Path.Combine(home, "sdk"), Path.Combine(home, "avd"));
    var backups = new DeviceBackup(sdk, AndroidProfile.Android14);
    string device = Path.GetDirectoryName(sdk.AvdConfig(AndroidProfile.Android14))!, data = Path.Combine(device, "userdata-qemu.img.qcow2");
    var now = new DateTime(2026, 12, 23, 14, 30, 0);
    True(!backups.HasData && !backups.IsWeeklyDue(now) && backups.List().Count == 0);
    try { backups.CreateAsync(BackupKind.Manual, now).Wait(); throw new Exception("Fehler erwartet"); }
    catch (AggregateException e) when (e.InnerException is PlayException) { }

    Directory.CreateDirectory(Path.Combine(device, "snapshots", "default_boot"));
    Directory.CreateDirectory(Path.Combine(device, "modem_simulator"));
    File.WriteAllText(Path.Combine(device, "snapshots", "default_boot", "ram.img"), "riesig");
    File.WriteAllText(Path.Combine(device, "multiinstance.lock"), "");
    File.WriteAllText(Path.Combine(device, "modem_simulator", "sim.xml"), "sim");
    File.WriteAllText(sdk.AvdConfig(AndroidProfile.Android14), "config");
    File.WriteAllText(data, "Level 1");
    True(backups.IsWeeklyDue(now));
    var first = backups.CreateAsync(BackupKind.Weekly, now).Result;
    Equal(16L, first.Bytes);
    True(!Directory.Exists(Path.Combine(first.Folder, "snapshots")) && !File.Exists(Path.Combine(first.Folder, "multiinstance.lock")));
    True(File.Exists(Path.Combine(device, "snapshots", "default_boot", "ram.img"))); // das laufende Android behält seinen Schnellstart
    True(!backups.IsWeeklyDue(now.AddDays(6)) && backups.IsWeeklyDue(now.AddDays(8)));

    File.WriteAllText(data, "Level 9");
    backups.RestoreAsync(backups.List()[0], now.AddHours(1)).Wait();
    Equal("Level 1", File.ReadAllText(data));
    True(!Directory.Exists(Path.Combine(device, "snapshots")) && !File.Exists(Path.Combine(device, "sicherung.json")) && !Directory.Exists(device + ".neu"));
    var before = backups.List()[0];
    Equal(BackupKind.BeforeRestore, before.Kind);
    Equal("Level 9", File.ReadAllText(Path.Combine(before.Folder, "userdata-qemu.img.qcow2")));
    Equal("sim", File.ReadAllText(Path.Combine(device, "modem_simulator", "sim.xml")));

    Directory.CreateDirectory(Path.Combine(backups.Home, "2026-01-01 00-00-00.unfertig"));
    for (int day = 1; day <= 3; day++) backups.CreateAsync(BackupKind.Manual, now.AddDays(day)).Wait();
    Equal("26 Manual, 25 Manual, 24 Manual, 23 BeforeRestore", string.Join(", ", backups.List().Select(b => $"{b.Created.Day} {b.Kind}")));
    Equal(4, Directory.GetDirectories(backups.Home).Length);

    using (var cancelled = new CancellationTokenSource())
    {
        cancelled.Cancel();
        try { backups.RestoreAsync(backups.List()[0], now, cancel: cancelled.Token).Wait(); throw new Exception("Abbruch erwartet"); }
        catch (AggregateException e) when (e.InnerException is OperationCanceledException) { }
        Equal("Level 1", File.ReadAllText(data)); // abgebrochen heißt unverändert
    }

    Directory.Move(device, device + ".neu");
    backups.Repair();
    Equal("Level 1", File.ReadAllText(data));
});

Test("Kiosk, Android-Desktop und Play Store ohne Spiel", () =>
{
    const string list = """
        RootTask id=1 bounds=[0,0][1280,720] displayId=0 userId=0
          taskId=7: de.beispiel.app.pro/x.Main bounds=[0,0][1280,720] userId=0 visible=true topActivity=ComponentInfo{de.beispiel.app.pro/x.Main}
        RootTask id=9 bounds=[0,0][1280,720] displayId=0 userId=0
          taskId=12: de.beispiel.app/x.Main bounds=[0,0][1280,720] userId=0 visible=false
        """;
    Equal(12, AdbClient.ParseTask(list, "de.beispiel.app", onlyVisible: false));
    Equal(null, AdbClient.ParseTask(list, "de.beispiel.app", onlyVisible: true));
    Equal(7, AdbClient.ParseTask(list, "de.beispiel.app.pro", onlyVisible: true));
    if (OperatingSystem.IsWindows()) return;

    var sdk = FakeSdk("""
        echo "$@" >> "$D/adb.log"
        case "$*" in
          *"emu avd name"*) [ -f "$D/on" ] && echo andromedock-34 || exit 1;;
          *ce_available*) echo true;;
          *boot_completed*) [ -f "$D/on" ] && echo 1 || exit 1;;
          *"emu kill"*) rm -f "$D/on";;
          *install*) echo Success;;
          *"resolve-activity"*vending*) echo com.android.vending/.AssetBrowserActivity;;
          *"task lock stop"*) rm -f "$D/pin";;
          *"task lock"*) touch "$D/pin"; rm -f "$D/slipped";;
          *mLockTaskModeState*) [ -f "$D/pin" ] && echo mLockTaskModeState=PINNED || echo mLockTaskModeState=NONE
            [ -f "$D/slipped" ] && echo "mCurrentFocus=com.google.android.apps.nexuslauncher/.NexusLauncherActivity" || echo "mCurrentFocus=de.beispiel.app/.Start";;
          *"stack list"*) [ -f "$D/visible" ] && echo "taskId=5: de.beispiel.app/.Start visible=true" || echo "taskId=5: de.beispiel.app/.Start visible=false";;
        esac
        """, """
        [ "$1" = "-accel-check" ] && exit 0
        echo start >> "$D/emu.log"; touch "$D/on"; while [ -f "$D/on" ]; do sleep 0.1; done
        """, out string log);
    string pin = Path.Combine(log, "pin"), visible = Path.Combine(log, "visible");
    var session = new GameSession(sdk);
    var app = Read(Zip(("AndroidManifest.xml", Axml(Manifest(orientation: 1)))));
    session.PlayAsync(app, AndroidProfile.Android14, 16, new Progress<string>()).Wait();
    session.KeepInGameAsync(true).Wait();
    True(!File.Exists(pin)); // das Spiel ist noch nicht zu sehen
    File.WriteAllText(visible, "");
    session.KeepInGameAsync(true).Wait();
    True(File.Exists(pin));
    File.Delete(pin);
    File.Delete(visible);
    session.KeepInGameAsync(true).Wait();
    True(File.Exists(pin)); // mit der Android-Geste gelöst: wieder nach vorn holen
    string slipped = Path.Combine(log, "slipped");
    File.WriteAllText(slipped, "");
    session.KeepInGameAsync(true).Wait();
    True(File.Exists(pin) && !File.Exists(slipped)); // angeheftet, aber hinausgewischt
    session.KeepInGameAsync(false).Wait();
    True(!File.Exists(pin));

    session.KeepInGameAsync(true).Wait();
    File.WriteAllText(pin, "");
    session.OpenStoreAsync(AndroidProfile.Android14, 16, new Progress<string>()).Wait();
    True(!File.Exists(pin) && File.ReadAllText(Path.Combine(log, "adb.log")).Contains("am start -W -n 'com.android.vending/.AssetBrowserActivity'"));
    session.OpenDesktopAsync(AndroidProfile.Android14, 16, new Progress<string>()).Wait();
    session.KeepInGameAsync(true).Wait();
    True(!File.Exists(pin)); // ohne Spiel wird nichts angeheftet
    Equal(1, File.ReadAllLines(Path.Combine(log, "emu.log")).Length); // trotz Hochformat des Spiels kein Neustart

    session.PlayAsync(app, AndroidProfile.Android14, 16, new Progress<string>()).Wait();
    session.CloseGameAsync().Wait();
    True(session.IsRunning && File.ReadAllLines(Path.Combine(log, "adb.log"))[^1].EndsWith("am force-stop de.beispiel.app"));
    session.StopAsync().Wait();
});

Test("Play Store: Dateifassung nur nach Zustimmung entfernen, Store-Fassung nicht überschreiben", () =>
{
    const string list = "package:de.beispiel.app.pro  installer=com.android.vending\npackage:de.beispiel.app  installer=null";
    Equal(InstallSource.File, AdbClient.ParseInstallSource(list, "de.beispiel.app"));
    Equal(InstallSource.PlayStore, AdbClient.ParseInstallSource(list, "de.beispiel.app.pro"));
    Equal(InstallSource.None, AdbClient.ParseInstallSource(list, "de.beispiel"));
    if (OperatingSystem.IsWindows()) return;

    var sdk = FakeSdk("""
        echo "$@" >> "$D/adb.log"
        case "$*" in
          *"emu avd name"*) [ -f "$D/on" ] && echo andromedock-34 || exit 1;;
          *ce_available*) echo true;;
          *boot_completed*) [ -f "$D/on" ] && echo 1 || exit 1;;
          *"emu kill"*) rm -f "$D/on";;
          *resolve-activity*) printf 'priority=0\nde.beispiel.app/de.beispiel.app.Neu\n';;
          *market:*) [ -f "$D/tried" ] || { touch "$D/tried"; echo "Error: Activity not started"; };;
          *"packages -i"*) echo "package:de.beispiel.app  installer=$(cat "$D/source")";;
          *install*) echo Success;;
        esac
        """, """
        [ "$1" = "-accel-check" ] && exit 0
        touch "$D/on"; while [ -f "$D/on" ]; do sleep 0.1; done
        """, out string log);
    var session = new GameSession(sdk);
    var app = Read(Zip(("AndroidManifest.xml", Axml(Manifest()))));
    string Commands() { string text = File.ReadAllText(Path.Combine(log, "adb.log")); File.Delete(Path.Combine(log, "adb.log")); return text; }
    bool Open(bool agree) => session.OpenStoreAsync(app, AndroidProfile.Android14, 16, new Progress<string>(), () => agree).Result;

    File.WriteAllText(Path.Combine(log, "source"), "null");
    True(!Open(false) && !Commands().Contains("uninstall"));
    True(Open(true));
    string opened = Commands();
    True(opened.Contains("uninstall de.beispiel.app") && opened.Contains("market://details?id=de.beispiel.app"));
    Equal(3, opened.Split("market://").Length); // erster Versuch scheitert absichtlich
    session.PlayAsync(app, AndroidProfile.Android14, 16, new Progress<string>(), reuseInstalled: true).Wait();
    True(!Commands().Contains("install"));
    File.WriteAllText(Path.Combine(log, "source"), "com.android.vending");
    session.PlayAsync(app, AndroidProfile.Android14, 16, new Progress<string>()).Wait();
    True(Commands() is var play && !play.Contains("install -r") && play.Contains("am start -W -n 'de.beispiel.app/de.beispiel.app.Neu'"));
    session.StopAsync().Wait();
});

Test("Abgestürzter Emulator und fehlende Einrichtung werden erklärt", () =>
{
    var app = App() with { PackageName = "a.b" };
    string Error(AndroidSdk sdk, AndroidProfile profile)
    {
        var session = new GameSession(sdk);
        try { session.PlayAsync(app, profile, 16, new Progress<string>()).GetAwaiter().GetResult(); }
        catch (PlayException e) { True(!session.IsRunning); return $"{e.GetType().Name}: {e.Message}\n{session.Log}"; }
        return "kein Fehler";
    }
    True(Error(new AndroidSdk(temp, temp), AndroidProfile.Android14).Contains("SetupRequiredException"));
    if (OperatingSystem.IsWindows()) return;
    var broken = FakeSdk("exit 1", "[ $1 = -accel-check ] && exit 0; echo 'FATAL | Not enough space to create userdata partition.' >&2; sleep 0.3; exit 1", out _);
    True(Error(broken, AndroidProfile.Android14).Contains("zu wenig Platz"));
    var noWhpx = FakeSdk("exit 1", "echo 'WHPX is not installed'; exit 6", out _);
    string missing = Error(noWhpx, AndroidProfile.Android14);
    True(missing.StartsWith("HypervisorMissingException") && missing.Contains("WHPX is not installed"));
    True(Error(broken, AndroidProfile.Android16).Contains("Android 16 ist noch nicht eingerichtet"));
});

Test("Streikt der Grafiktreiber, startet Android im zweiten Anlauf mit automatischer Grafik", () =>
{
    if (OperatingSystem.IsWindows()) return;
    var sdk = FakeSdk("""
        case "$*" in
          *"emu avd name"*) [ -f "$D/on" ] && echo andromedock-34 || exit 1;;
          *ce_available*) echo true;;
          *boot_completed*) [ -f "$D/on" ] && echo 1 || exit 1;;
          *"emu kill"*) rm -f "$D/on";;
          *install*) echo Success;;
        esac
        """, """
        case "$*" in
          -accel-check) exit 0;;
          *"-gpu host"*) echo "GL driver crashed"; sleep 0.3; exit 3;;
        esac
        touch "$D/on"; while [ -f "$D/on" ]; do sleep 0.1; done
        """, out _);
    var session = new GameSession(sdk);
    session.PlayAsync(Read(Zip(("AndroidManifest.xml", Axml(Manifest())))), AndroidProfile.Android14, 16, new Progress<string>()).Wait();
    True(session.IsRunning && session.Setup.Contains("Grafik auto") && session.Log.Contains("GL driver crashed"));
    session.StopAsync().Wait();
});

Test("Protokoll: Rauschen weg, Wiederholungen gezählt, Reihenfolge bleibt", () =>
{
    var log = new EmulatorLog();
    foreach (string noise in new[] { "INFO | Ignore IPv6 address: a00b:7041::0", "wifi_ssid: None,", "wifi: WifiConfig {", "},", "}", "netsim I 12-23 x" }) log.Add(noise);
    foreach (int id in new[] { 360, 401, 414 }) { log.Add($"ERROR | Failed to find ColorBuffer: {id}"); log.Add("ERROR | Failed to bind"); }
    log.Add("INFO | fertig");
    Equal("ERROR | Failed to find ColorBuffer: 360 (3×)\nERROR | Failed to bind (3×)\nINFO | fertig", log.ToString());
    for (int i = 0; i < 30; i++) log.Add("INFO | " + new string((char)('a' + i % 26), i + 1));
    string summary = log.Summarize();
    True(summary.StartsWith("ERROR | Failed to find ColorBuffer: 360 (3×)") && !summary.Contains("fertig"));
    Equal(10, summary.Split('\n').Length);
});

Test("Bibliothek: speichern, sortieren, entfernen, Beschädigtes überspringen", () =>
{
    string folder = Path.Combine(temp, "library");
    var store = new LibraryStore(folder);
    Equal(0, store.Load().Count);
    var icon = new byte[] { 1, 2, 3 };
    var older = App(abis: ["arm64-v8a"]) with { PackageName = "a.alt", Label = "Älter", Icon = icon, LegacyPageSizeLibraries = new Dictionary<string, int> { ["arm64-v8a"] = 3 } };
    True(store.TrySave(new LibraryEntry(older, 34, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc))));
    True(store.TrySave(new LibraryEntry(older with { PackageName = "a.neu" }, 36, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc))));
    Equal("a.neu,a.alt", string.Join(',', store.Load().Select(e => e.App.PackageName)));
    var loaded = store.Find("a.alt")!;
    True(loaded.App.Icon!.SequenceEqual(icon) && loaded.App.LegacyPageSizeLibraries["arm64-v8a"] == 3 && loaded.Profile == AndroidProfile.Android14);
    foreach (string broken in new[] { "", "null", "{}", "{\"App\":{\"PackageName\":\"a.b\"},\"ApiLevel\":34}" }) File.WriteAllText(Path.Combine(folder, "app-x.y.json"), broken);
    File.WriteAllText(Path.Combine(folder, "app-x.z.json"), File.ReadAllText(Path.Combine(folder, "app-a.alt.json")).Replace("a.alt", "a.b;reboot"));
    Equal(2, store.Load().Count);
    True(store.Find("../../etc") is null);
    store.Remove(loaded);
    Equal(1, store.Load().Count);
});

Test("Startwunsch: Datei, Spiel oder nichts", () =>
{
    Equal(new LaunchRequest(null, "com.ea.game.pvz2_row"), LaunchRequest.Parse(["--play", "com.ea.game.pvz2_row"]));
    Equal(new LaunchRequest("C:\\x.apk", null), LaunchRequest.Parse(["C:\\x.apk"]));
    foreach (string[] args in new string[][] { [], ["--play"], ["--play", "a;b"], ["--unbekannt"] }) Equal(new LaunchRequest(null, null), LaunchRequest.Parse(args));
});

Test("Tonzustand zusammenfassen und Ausgabeweg übernehmen", () =>
{
    const string audio = "- STREAM_MUSIC:\n   Muted: false\n  AudioPlaybackConfiguration piid:7 state:started\n  AudioPlaybackConfiguration piid:9 state:idle";
    Equal("Soundkarte vorhanden, 1 aktive Wiedergaben", AdbClient.SummarizeSound(" 0 [VirtIOSoundCard]: virtio-snd", audio));
    True(AdbClient.SummarizeSound("--- no soundcards ---", "- STREAM_MUSIC:\n Muted: true").StartsWith("keine Soundkarte, 0") );
    Equal(SoundOutput.DirectSound, HardwarePlan.For(2048, AppOrientation.Any, 16, 8, RenderSettings.Default with { Sound = SoundOutput.DirectSound }).Sound);
});

Test("Vollbild: Rand ausgleichen, alte Maße nicht verwenden, stabil bleiben", () =>
{
    var monitor = new PixelRect(0, 0, 3840, 2160);
    // Fenster schon groß, Bild noch in alter Größe: genau der Fall, in dem das Bild über den Monitor hinauswuchs
    Equal(null, PixelRect.WindowFor(monitor, monitor, new PixelRect(8, 8, 1719, 971)));
    var wanted = PixelRect.WindowFor(monitor, monitor, new PixelRect(8, 8, 3832, 2152))!.Value;
    Equal(new PixelRect(-8, -8, 3848, 2168), wanted);
    True(PixelRect.WindowFor(monitor, wanted, monitor)!.Value.IsClose(wanted));
    Equal(new PixelRect(440, 0, 3000, 1440), new PixelRect(0, 0, 3440, 1440).Fit(1920, 1080));
});

Test("Startbildschirm: Antwort von Android auswerten", () =>
{
    Equal("a.b/.Main$1", AdbClient.ParseComponent("priority=0 preferredOrder=0 match=0x108000\na.b/.Main$1", "a.b"));
    foreach (string answer in new[] { "No activity found", "", "a.bc/.Main", "a.b/x';reboot" }) Equal(null, AdbClient.ParseComponent(answer, "a.b"));
});

Test("Lautstärke lesen", () =>
{
    Equal((5, 15), AdbClient.ParseVolume("[V] will get volume\n[V] volume is 5 in range [0..15]")!.Value);
    True(AdbClient.ParseVolume("media: not found") is null);
});

Test("Einrichtung: Pakete finden, abgebrochenen Download fortsetzen, prüfen, Gerät anlegen", () =>
{
    const string image = "system-images;android-34;google_apis_playstore;x86_64";
    byte[] tools = Zip(("platform-tools/source.properties", [1]), ("platform-tools/adb.exe", [1])),
        emulator = Zip(("emulator/source.properties", [1])), system = Zip(("x86_64/source.properties", [1]), ("x86_64/system.img", System.Security.Cryptography.RandomNumberGenerator.GetBytes(300_000)));
    static string Sha(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(data)).ToLowerInvariant();
    static string Entry(string path, string channel, string file, byte[] data, string? os = null, string? sha = null) => $"""
        <remotePackage path="{path}"><uses-license ref="lizenz"/><channelRef ref="{channel}"/><archives>
        <archive><complete><size>1</size><checksum>x</checksum><url>falsch.zip</url></complete><host-os>macosx</host-os></archive>
        <archive><complete><size>{data.Length}</size><checksum>{sha ?? Sha(data)}</checksum><url>{file}</url></complete>{(os is null ? "" : $"<host-os>{os}</host-os>")}</archive>
        </archives></remotePackage>
        """;
    static byte[] Index(params string[] entries) => Encoding.UTF8.GetBytes($"<r:repo xmlns:r=\"x\"><license id=\"lizenz\">Text</license>{string.Concat(entries)}</r:repo>");
    var files = new Dictionary<string, byte[]>
    {
        ["/repository2-3.xml"] = Index(Entry("platform-tools", "channel-0", "tools.zip", tools, "windows"),
            Entry("emulator", "channel-3", "canary.zip", tools, "windows"), Entry("emulator", "channel-0", "emulator.zip", emulator, "windows")),
        ["/sys-img/google_apis_playstore/sys-img2-3.xml"] = Index(Entry(image, "channel-0", "image.zip", system)),
        ["/tools.zip"] = tools, ["/emulator.zip"] = emulator, ["/sys-img/google_apis_playstore/image.zip"] = system,
    };
    var server = new Andromedock.Tests.FakeServer(files);
    using var http = new HttpClient(server);
    string folder = Path.Combine(temp, "einrichtung");
    var sdk = new AndroidSdk(Path.Combine(folder, "sdk"), Path.Combine(folder, "avd"));
    var installer = new AndroidInstaller(sdk, http, new Uri("https://test.invalid/"));
    var plan = installer.PlanAsync(AndroidProfile.Android14).Result;
    Equal("platform-tools,emulator," + image, string.Join(',', plan.Packages.Select(p => p.Path)));
    Equal(1, plan.Licenses.Count);

    server.BreakAfter = 1000; // Verbindung reißt mitten im großen Paket ab
    try { installer.InstallAsync(plan with { Packages = [plan.Packages[2]] }, new Progress<SetupProgress>()).Wait(); } catch (AggregateException) { }
    server.BreakAfter = null;
    True(!sdk.HasPackage(image));
    if (Environment.GetEnvironmentVariable("CI") is null || new DriveInfo(temp).AvailableFreeSpace > plan.DiskBytes)
    {
        installer.InstallAsync(plan, new Progress<SetupProgress>()).Wait();
        True(server.Resumed);
        True(sdk.HasPackage(image) && sdk.HasPackage("emulator") && !Directory.EnumerateFileSystemEntries(Path.Combine(sdk.Root, ".download")).Any());
        string config = File.ReadAllText(sdk.AvdConfig(AndroidProfile.Android14));
        True(config.Contains("image.sysdir.1=system-images\\android-34\\google_apis_playstore\\x86_64\\\n") && config.Contains("target=android-34\n"));
        True(File.ReadAllText(Path.Combine(sdk.AvdHome, "andromedock-34.ini")).Contains("andromedock-34.avd\n"));
        Equal(0, installer.PlanAsync(AndroidProfile.Android14).Result.Packages.Count);
    }

    // Falsche Prüfsumme: nichts installieren, Rest löschen
    var bad = new AndroidPackage("kaputt", new Uri("https://test.invalid/tools.zip"), new string('0', 40), tools.Length, "", "");
    string message = "";
    try { installer.InstallAsync(new SetupPlan(AndroidProfile.Android14, [bad]), new Progress<SetupProgress>()).GetAwaiter().GetResult(); } catch (PlayException e) { message = e.Message; }
    True(message.Contains("beschädigt") && !sdk.HasPackage("kaputt"));
});

Test("Installationsfehler werden übersetzt", () =>
{
    True(AdbClient.ExplainInstallError("Failure [INSTALL_FAILED_OLDER_SDK: x]").Contains("neuere Android-Version"));
    True(AdbClient.ExplainInstallError("adb: device offline").Contains("device offline"));
});

Directory.Delete(temp, true);
Console.WriteLine($"\n{passed} bestanden, {failed} fehlgeschlagen");
return failed == 0 ? 0 : 1;

AndroidSdk FakeSdk(string adb, string emulator, out string log)
{
    string root = Directory.CreateDirectory(Path.Combine(temp, Path.GetRandomFileName())).FullName;
    var sdk = new AndroidSdk(root, Path.Combine(root, "avd"));
    foreach (var (file, script) in new[] { (sdk.Adb, adb), (sdk.Emulator, emulator) })
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, $"#!/bin/sh\nD='{root}'\n{script}\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    string image = sdk.PackagePath(AndroidProfile.Android14.SystemImage);
    Directory.CreateDirectory(image);
    File.WriteAllText(Path.Combine(image, "source.properties"), "");
    string config = sdk.AvdConfig(AndroidProfile.Android14);
    Directory.CreateDirectory(Path.GetDirectoryName(config)!);
    File.WriteAllText(config, "image.sysdir.1=x\n");
    log = root;
    return sdk;
}

ApkInfo Read(byte[] apk, string language = "de")
{
    string path = Path.Combine(temp, "test.apk");
    File.WriteAllBytes(path, apk);
    return ApkReader.Read(path, [language]);
}

/// Ein anderes Laufwerk, soweit der Rechner eins hat.
static string? SecondDrive(string home) => OperatingSystem.IsWindows()
    ? DriveInfo.GetDrives().FirstOrDefault(d => d is { DriveType: DriveType.Fixed, IsReady: true, DriveFormat: "NTFS" } && !home.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase))?.Name
    : Directory.Exists("/dev/shm") ? "/dev/shm" : null;

void Test(string name, Action body)
{
    try { body(); passed++; Console.WriteLine($"  ok      {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"  FEHLER  {name}\n          {e.GetType().Name}: {e.Message}\n{e.StackTrace}"); }
}

static ApkInfo App(int min = 26, int target = 36, string[]? abis = null) => new("", 0, "a.b", "A", "1", 1, min, target,
    null, AppOrientation.Any, abis ?? [], new Dictionary<string, int>(), false, null);
static int? Recommended(ApkInfo app) => CompatibilityAdvisor.Recommend(CompatibilityAdvisor.Evaluate(app))?.Profile.ApiLevel;
static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"erwartet '{expected}', erhalten '{actual}'");
}
static void True(bool value) => Equal(true, value);
static void Fails(Action action)
{
    try { action(); } catch (ApkFormatException) { return; }
    throw new Exception("Es wurde kein Fehler gemeldet.");
}

static void Inspect(string path)
{
    var app = ApkReader.Read(path);
    Console.WriteLine($"{app.Label} | {app.PackageName} | {app.VersionName} ({app.VersionCode}) | min {app.MinSdk} target {app.TargetSdk}");
    Console.WriteLine($"  Start {app.LaunchActivity} | {app.Orientation} | ABI {string.Join(',', app.Abis)} | Icon {app.Icon?.Length ?? 0} Bytes");
    foreach (var report in CompatibilityAdvisor.Evaluate(app))
        Console.WriteLine($"  {report.Profile.Name}: {report.Level} {string.Join(" ", report.Notes)}");
}
