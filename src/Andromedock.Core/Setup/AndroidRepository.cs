using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Andromedock.Core.Play;

namespace Andromedock.Core.Setup;

/// <param name="Path">Paketname bei Google, zugleich der Zielordner im SDK.</param>
public sealed record AndroidPackage(string Path, Uri Url, string Sha1, long Size, string LicenseId, string LicenseText);

/// <summary>Liest Googles öffentliche Paketlisten, aus denen auch Android Studio lädt.</summary>
public sealed class AndroidRepository(HttpClient http, Uri? root = null)
{
    public static readonly Uri Google = new("https://dl.google.com/android/repository/");

    private const string StableChannel = "channel-0";
    private readonly Uri _root = root ?? Google;
    private readonly Dictionary<string, (Uri Url, XElement Root)> _indexes = [];

    public async Task<AndroidPackage> FindAsync(string path, CancellationToken cancel = default)
    {
        string index = path.StartsWith("system-images;", StringComparison.Ordinal)
            ? "sys-img/google_apis_playstore/sys-img2-3.xml" : "repository2-3.xml";
        var (url, repository) = await LoadAsync(index, cancel);

        var package = repository.Elements().FirstOrDefault(e => e.Name.LocalName == "remotePackage"
                && (string?)e.Attribute("path") == path && (string?)Child(e, "channelRef")?.Attribute("ref") == StableChannel)
            ?? throw Changed(path);
        var archive = Child(package, "archives")?.Elements().FirstOrDefault(FitsThisPc) ?? throw Changed(path);
        var complete = Child(archive, "complete") ?? throw Changed(path);

        string licenseId = (string?)Child(package, "uses-license")?.Attribute("ref") ?? "";
        string license = repository.Elements().FirstOrDefault(e => e.Name.LocalName == "license" && (string?)e.Attribute("id") == licenseId)?.Value.Trim() ?? "";
        if (license.Length == 0
            || Child(complete, "checksum")?.Value.Trim() is not { Length: 40 } sha1
            || !long.TryParse(Child(complete, "size")?.Value, CultureInfo.InvariantCulture, out long size)
            || !Uri.TryCreate(url, Child(complete, "url")?.Value ?? "", out var download)
            || download.Host != _root.Host || download.Scheme != _root.Scheme) throw Changed(path);
        return new AndroidPackage(path, download, sha1, size, licenseId, license);
    }

    private static bool FitsThisPc(XElement archive)
        => Child(archive, "host-os")?.Value is null or "windows" && Child(archive, "host-arch")?.Value is null or "x64";

    private async Task<(Uri, XElement)> LoadAsync(string index, CancellationToken cancel)
    {
        if (_indexes.TryGetValue(index, out var known)) return known;
        var url = new Uri(_root, index);
        await using var stream = await http.GetStreamAsync(url, cancel);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { Async = true, DtdProcessing = DtdProcessing.Prohibit });
        try
        {
            var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancel);
            return _indexes[index] = (url, document.Root!);
        }
        catch (XmlException) { throw Changed(index); }
    }

    private static XElement? Child(XElement element, string name) => element.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static PlayException Changed(string what)
        => new(F($"„{what}“ steht nicht wie erwartet in Googles Paketliste. Vermutlich braucht Andromedock ein Update."));
}
