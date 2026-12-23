using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Andromedock.Core.Apk;

/// <summary>
/// Liest Metadaten aus .apk, .apks, .xapk und .apkm, ohne Android SDK, adb oder Internet.
/// </summary>
public static partial class ApkReader
{
    private const long MaxManifestBytes = 32L << 20, MaxTableBytes = 256L << 20, MaxIconBytes = 16L << 20;
    private const int MaxSplits = 500;

    public static IReadOnlyList<string> SupportedExtensions { get; } = [".apk", ".apks", ".xapk", ".apkm"];

    /// <param name="languages">Bevorzugte Sprachen für den App-Namen, z. B. "de". Standard: Windows-Sprache.</param>
    /// <exception cref="ApkFormatException">Die Datei ist kein lesbares Android-Paket.</exception>
    public static ApkInfo Read(string path, IReadOnlyList<string>? languages = null)
    {
        languages ??= [CultureInfo.CurrentUICulture.TwoLetterISOLanguageName];
        long size = new FileInfo(path).Length;
        try
        {
            using var zip = ZipFile.OpenRead(path);
            var info = zip.GetEntry("AndroidManifest.xml") is not null
                ? ReadPackage(new Package(zip), languages)
                : ReadBundle(zip, languages);
            return info with { FilePath = path, SizeBytes = size };
        }
        catch (InvalidDataException e)
        {
            throw new ApkFormatException(T("Die Datei ist kein gültiges Android-Paket oder unvollständig heruntergeladen."), e);
        }
    }

    /// <summary>Liest eine in Android installierte App. Ihre Bilder liegen oft in eigenen Teilen je Bildschirmdichte.</summary>
    internal static ApkInfo ReadInstalled(string main, IReadOnlyList<string> images, IEnumerable<string> splitAbis)
    {
        var zips = new List<ZipArchive>();
        try
        {
            zips.Add(ZipFile.OpenRead(main));
            if (zips[0].GetEntry("AndroidManifest.xml") is null) throw new ApkFormatException(T("Dem Paket fehlt der Hauptteil der App (base.apk)."));
            var package = new Package(zips[0]);
            foreach (string file in images)
            {
                var zip = ZipFile.OpenRead(file);
                zips.Add(zip);
                if (zip.GetEntry("AndroidManifest.xml") is not null) package.Images.Add(new Package(zip));
            }
            var app = ReadPackage(package, [CultureInfo.CurrentUICulture.TwoLetterISOLanguageName]);
            return app with { SizeBytes = new FileInfo(main).Length, Abis = [.. app.Abis.Union(splitAbis).Order(StringComparer.Ordinal)] };
        }
        catch (InvalidDataException e) { throw new ApkFormatException(T("Die installierte App ist nicht lesbar."), e); }
        finally { foreach (var zip in zips) zip.Dispose(); }
    }

    public static bool IsValidPackageName(string? name) => name is { Length: > 0 and <= 255 } && PackageNamePattern().IsMatch(name);

    /// <summary>"" für den Hauptteil, sonst der Split-Name; null, wenn es kein APK ist.</summary>
    internal static string? ReadSplitName(string path)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            return zip.GetEntry("AndroidManifest.xml") is null ? null : new Package(zip, false).Manifest.Attr("split")?.Text ?? "";
        }
        catch (InvalidDataException) { return null; }
    }

    // ---- Split-Pakete ----

    private static ApkInfo ReadBundle(ZipArchive bundle, IReadOnlyList<string> languages)
    {
        var parts = bundle.Entries
            .Where(e => e.FullName.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)
                        && !e.FullName.StartsWith("standalones/", StringComparison.Ordinal))
            .ToList();
        if (parts.Count == 0) throw new ApkFormatException(T("In dieser Datei steckt keine Android-App."));
        if (parts.Count > MaxSplits) throw new ApkFormatException(T("Das Paket enthält ungewöhnlich viele Teile."));

        ApkInfo? main = null;
        var abis = new SortedSet<string>(StringComparer.Ordinal);
        var legacy = new Dictionary<string, int>();

        foreach (var part in parts)
        {
            // Auf Platte statt im RAM: einzelne Teile können mehrere hundert MB groß sein.
            using var file = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            using (var source = part.Open()) source.CopyTo(file);
            file.Position = 0;

            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            if (zip.GetEntry("AndroidManifest.xml") is null) continue;
            var package = new Package(zip);

            if (main is null && package.Manifest.Attr("split") is null) main = ReadPackage(package, languages);
            var (partAbis, partLegacy) = ReadNativeLibraries(zip);
            abis.UnionWith(partAbis);
            foreach (var (abi, count) in partLegacy) legacy[abi] = legacy.GetValueOrDefault(abi) + count;
        }

        if (main is null) throw new ApkFormatException(T("Dem Paket fehlt der Hauptteil der App (base.apk)."));
        return main with { Abis = [.. abis], LegacyPageSizeLibraries = legacy, IsBundle = true };
    }

    // ---- Einzelnes APK ----

    private sealed class Package
    {
        public ZipArchive Zip { get; }
        public AxmlElement Manifest { get; }
        public ResourceTable? Resources { get; }

        /// <summary>Teile mit Bildern für bestimmte Bildschirmdichten.</summary>
        public List<Package> Images { get; } = [];

        /// <summary>Die Teile zuerst: Dort liegen die scharfen Bilder, im Hauptteil oft nur eine Vektorfassung.</summary>
        public IEnumerable<Package> All => Images.Append(this);

        public Package(ZipArchive zip, bool withResources = true)
        {
            Zip = zip;
            Manifest = AxmlDocument.Parse(ReadEntry(zip.GetEntry("AndroidManifest.xml")!, MaxManifestBytes));
            if (Manifest.Name != "manifest") throw new ApkFormatException(T("Das Manifest der App ist ungültig."));
            if (withResources && zip.GetEntry("resources.arsc") is { } table)
            {
                // Ohne Tabelle fehlen nur Name und Icon, die App bleibt installierbar.
                try { Resources = new ResourceTable(ReadEntry(table, MaxTableBytes)); }
                catch (ApkFormatException) { }
            }
        }

        public string? Text(AxmlAttribute? attribute, IReadOnlyList<string> languages)
            => attribute?.Reference is { } reference ? Resources?.ResolveString(reference, languages) : attribute?.Text;
    }

    private static ApkInfo ReadPackage(Package package, IReadOnlyList<string> languages)
    {
        var manifest = package.Manifest;
        string name = manifest.Attr("package")?.Text ?? "";
        // Der Name landet später in Pfaden und adb-Befehlen, deshalb streng prüfen.
        if (!IsValidPackageName(name))
            throw new ApkFormatException(T("Das Manifest enthält keinen gültigen Paketnamen."));

        var sdk = manifest.Elements("uses-sdk").FirstOrDefault();
        int minSdk = sdk?.Attr(AndroidAttr.MinSdkVersion)?.Int ?? 1;
        int targetSdk = sdk?.Attr(AndroidAttr.TargetSdkVersion)?.Int ?? minSdk;

        var app = manifest.Elements("application").FirstOrDefault() ?? new AxmlElement("application");
        var activities = app.Children.Where(c => c.Name is "activity" or "activity-alias").ToList();
        var launcher = activities.Find(IsLauncher);
        var (abis, legacy) = ReadNativeLibraries(package.Zip);

        return new ApkInfo(
            FilePath: "", SizeBytes: 0,
            PackageName: name,
            Label: CleanLabel(package.Text(app.Attr(AndroidAttr.Label), languages)
                              ?? package.Text(launcher?.Attr(AndroidAttr.Label), languages), name),
            VersionName: package.Text(manifest.Attr(AndroidAttr.VersionName), languages) ?? "",
            VersionCode: (uint)(manifest.Attr(AndroidAttr.VersionCode)?.Int ?? 0),
            MinSdk: minSdk, TargetSdk: targetSdk,
            LaunchActivity: launcher?.Attr(AndroidAttr.Name)?.Text is { Length: > 0 } activity ? Qualify(name, activity) : null,
            Orientation: DetectOrientation(activities, launcher),
            Abis: abis, LegacyPageSizeLibraries: legacy, IsBundle: false,
            Icon: FindIcon(package, app));
    }

    private static bool IsLauncher(AxmlElement activity) => activity.Elements("intent-filter").Any(filter =>
        Has(filter, "action", "android.intent.action.MAIN") && Has(filter, "category", "android.intent.category.LAUNCHER"));

    private static bool Has(AxmlElement filter, string element, string value)
        => filter.Elements(element).Any(e => e.Attr(AndroidAttr.Name)?.Text == value);

    private static string Qualify(string package, string activity)
        => activity[0] == '.' ? package + activity : activity.Contains('.') ? activity : $"{package}.{activity}";

    private static string CleanLabel(string? label, string package)
    {
        label = Whitespace().Replace(label ?? "", " ").Trim();
        if (label.Length == 0)
        {
            label = package[(package.LastIndexOf('.') + 1)..];
            label = char.ToUpperInvariant(label[0]) + label[1..];
        }
        if (label.Length <= 60) return label;
        int cut = char.IsHighSurrogate(label[59]) ? 59 : 60;
        return label[..cut];
    }

    /// <summary>Das Emulator-Display muss zur App passen, sonst zeigt Android schwarze Balken.</summary>
    private static AppOrientation DetectOrientation(List<AxmlElement> activities, AxmlElement? launcher)
    {
        if (Fixed(launcher) is not AppOrientation.Any and var start) return start;

        // Sonst nur, wenn sich die Mehrheit der Ansichten einig ist. Einzelne Ausreißer
        // wie eine Kameraansicht dürfen nicht die ganze App drehen.
        foreach (var orientation in new[] { AppOrientation.Portrait, AppOrientation.Landscape })
            if (activities.Count(a => Fixed(a) == orientation) * 2 > activities.Count) return orientation;
        return AppOrientation.Any;

        static AppOrientation Fixed(AxmlElement? activity) => (activity?.Attr(AndroidAttr.ScreenOrientation)?.Int) switch
        {
            1 or 7 or 9 or 12 => AppOrientation.Portrait,
            0 or 6 or 8 or 11 => AppOrientation.Landscape,
            _ => AppOrientation.Any,
        };
    }

    // ---- Native Bibliotheken ----

    private static (IReadOnlyList<string> Abis, Dictionary<string, int> Legacy) ReadNativeLibraries(ZipArchive zip)
    {
        var abis = new SortedSet<string>(StringComparer.Ordinal);
        var legacy = new Dictionary<string, int>();
        var head = new byte[ElfAlignment.HeaderBytes];

        foreach (var entry in zip.Entries)
        {
            var parts = entry.FullName.Split('/');
            if (parts.Length != 3 || parts[0] != "lib" || !parts[2].EndsWith(".so", StringComparison.Ordinal)) continue;
            string abi = parts[1];
            abis.Add(abi);
            if (abi is not ("x86_64" or "arm64-v8a")) continue;

            using var stream = entry.Open();
            int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            if (ElfAlignment.Supports16KbPages(head.AsSpan(0, read)) == false) legacy[abi] = legacy.GetValueOrDefault(abi) + 1;
        }
        return ([.. abis], legacy);
    }

    // ---- Icon ----

    private static byte[]? FindIcon(Package package, AxmlElement app)
    {
        foreach (uint id in (ReadOnlySpan<uint>)[AndroidAttr.Icon, AndroidAttr.RoundIcon])
            if (app.Attr(id) is { } icon && IconFrom(package, icon, 0) is { } data) return data;

        var fallback = package.All.SelectMany(p => p.Zip.Entries)
            .Where(e => IsBitmap(e.FullName) && LauncherIconName().IsMatch(e.FullName))
            .MaxBy(e => e.Length);
        return fallback is null ? null : TryReadBitmap(fallback);
    }

    private static byte[]? IconFrom(Package package, AxmlAttribute attribute, int depth)
    {
        IEnumerable<string> files = attribute.Reference is { } reference
            ? package.All.SelectMany(p => p.Resources?.ResolveFiles(reference) ?? [])
            : attribute.Text is { } text ? [text] : [];

        foreach (string file in files)
        {
            if (package.All.Select(p => p.Zip.GetEntry(file)).FirstOrDefault(e => e is not null) is not { } entry) continue;
            if (!file.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                if (TryReadBitmap(entry) is { } bitmap) return bitmap;
            }
            else if (depth < 3)
            {
                try
                {
                    var xml = AxmlDocument.Parse(ReadEntry(entry, MaxIconBytes));
                    if (IconFromXml(package, xml, depth + 1) is { } nested) return nested;
                }
                catch (ApkFormatException) { }
            }
        }
        return null;
    }

    /// <summary>Adaptive Icons: Vordergrund vor Hintergrund, sonst das erste Bitmap im Baum.</summary>
    private static byte[]? IconFromXml(Package package, AxmlElement element, int depth)
    {
        foreach (uint id in (ReadOnlySpan<uint>)[AndroidAttr.Drawable, AndroidAttr.Src])
            if (element.Attr(id) is { } attribute && IconFrom(package, attribute, depth) is { } data) return data;
        foreach (var child in element.Children.OrderBy(c => c.Name == "foreground" ? 0 : 1))
            if (IconFromXml(package, child, depth) is { } data) return data;
        return null;
    }

    private static bool IsBitmap(string file) => file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
        || file.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase);

    private static byte[]? TryReadBitmap(ZipArchiveEntry entry)
    {
        byte[] data;
        try { data = ReadEntry(entry, MaxIconBytes); }
        catch (ApkFormatException) { return null; }
        ReadOnlySpan<byte> d = data;
        bool png = d.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]);
        bool jpeg = d.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]);
        bool webp = d.Length > 12 && d.StartsWith("RIFF"u8) && d[8..].StartsWith("WEBP"u8);
        return png || jpeg || webp ? data : null;
    }

    /// <summary>Begrenzt die entpackte Größe, unabhängig davon, was im ZIP-Verzeichnis steht.</summary>
    private static byte[] ReadEntry(ZipArchiveEntry entry, long limit)
    {
        using var source = entry.Open();
        using var target = new MemoryStream();
        var buffer = new byte[81920];
        for (int read; (read = source.Read(buffer)) > 0;)
        {
            if (target.Length + read > limit) throw new ApkFormatException(F($"{entry.Name} ist ungewöhnlich groß."));
            target.Write(buffer, 0, read);
        }
        return target.ToArray();
    }

    [GeneratedRegex(@"\A[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+\z")]
    private static partial Regex PackageNamePattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^res/.*(ic_launcher|app_icon|ic_app)[^/]*$", RegexOptions.IgnoreCase)]
    private static partial Regex LauncherIconName();
}
