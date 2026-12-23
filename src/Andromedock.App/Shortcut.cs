using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Andromedock.Core;

namespace Andromedock.App;

/// <summary>Legt Verknüpfungen an, die ein Spiel direkt starten.</summary>
internal static class Shortcut
{
    /// <returns>Pfad der Verknüpfung auf dem Desktop.</returns>
    public static string Create(LibraryEntry entry, LibraryStore library, BitmapSource? icon, string person)
    {
        string path = entry.ShortcutPath ?? FreeDesktopPath(entry.App.Label);
        string executable = Environment.ProcessPath!;
        string iconPath = library.IconPath(entry.App.PackageName);
        if (icon is not null) WriteIcon(icon, iconPath);

        var link = (IShellLinkW)new ShellLink();
        link.SetPath(executable);
        link.SetArguments($"{LaunchRequest.PlayOption} {entry.App.PackageName}" + (person.Length > 0 ? $" {LaunchRequest.PersonOption} {person}" : ""));
        link.SetWorkingDirectory(Path.GetDirectoryName(executable)!);
        link.SetDescription(F($"{entry.App.Label} mit Andromedock starten"));
        link.SetIconLocation(File.Exists(iconPath) ? iconPath : executable, 0);
        ((IPersistFile)link).Save(path, true);
        return path;
    }

    private static string FreeDesktopPath(string label)
    {
        string name = string.Concat(label.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim().TrimEnd('.');
        if (name.Length == 0) name = "Android-App";
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string path = Path.Combine(desktop, name + ".lnk");
        for (int i = 2; File.Exists(path); i++) path = Path.Combine(desktop, $"{name} ({i}).lnk"); // nie eine fremde überschreiben
        return path;
    }

    /// <summary>Eine ICO-Datei darf ein PNG mit 256 Pixeln enthalten, Windows verkleinert es selbst.</summary>
    public static void WriteIcon(BitmapSource source, string path)
    {
        const int size = 256;
        var scaled = new TransformedBitmap(source, new ScaleTransform((double)size / source.PixelWidth, (double)size / source.PixelHeight));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(scaled));
        using var png = new MemoryStream();
        encoder.Save(png);

        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((ushort)0);
        writer.Write((ushort)1);          // Typ: Icon
        writer.Write((ushort)1);          // ein Bild
        writer.Write(0);                  // Breite und Höhe 0 bedeuten 256, keine Palette
        writer.Write((ushort)1);          // Farbebenen
        writer.Write((ushort)32);         // Bit pro Pixel
        writer.Write((uint)png.Length);
        writer.Write(22u);                // Beginn der Bilddaten
        writer.Write(png.ToArray());
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    // Reihenfolge entspricht der COM-Tabelle, nicht benutzte Methoden sind nur Platzhalter.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(nint file, int length, nint data, uint flags);
        void GetIDList(out nint list);
        void SetIDList(nint list);
        void GetDescription(nint text, int length);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory(nint path, int length);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
        void GetArguments(nint arguments, int length);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);
        void GetHotkey(out ushort key);
        void SetHotkey(ushort key);
        void GetShowCmd(out int command);
        void SetShowCmd(int command);
        void GetIconLocation(nint path, int length, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(nint window, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
}
