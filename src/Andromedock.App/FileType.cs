using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Andromedock.Core.Play;
using Microsoft.Win32;

namespace Andromedock.App;

/// <summary>Ein Doppelklick auf eine Belegung öffnet Andromedock. Gilt nur für den eigenen Benutzer, Administratorrechte braucht es nicht.</summary>
internal static class FileType
{
    private const string Classes = @"HKEY_CURRENT_USER\Software\Classes\", Name = "Andromedock.Belegung";

    public static void Register()
    {
        try
        {
            string command = $"\"{Environment.ProcessPath}\" \"%1\"";
            if (Registry.GetValue($@"{Classes}{Name}\shell\open\command", null, null) as string == command) return;
            Registry.SetValue(Classes + Name, null, T("Belegung für Andromedock"));
            Registry.SetValue($@"{Classes}{Name}\DefaultIcon", null, $"\"{Environment.ProcessPath}\",0");
            Registry.SetValue($@"{Classes}{Name}\shell\open\command", null, command);
            Registry.SetValue(Classes + SharedControls.Extension, null, Name);
            SHChangeNotify(0x08000000, 0, 0, 0);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { } // nur eine Bequemlichkeit
    }

    public static void Unregister()
    {
        try
        {
            using var classes = Registry.CurrentUser.OpenSubKey(@"Software\Classes", writable: true);
            classes?.DeleteSubKeyTree(Name, throwOnMissingSubKey: false);
            classes?.DeleteSubKeyTree(SharedControls.Extension, throwOnMissingSubKey: false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int happened, uint flags, nint first, nint second);
}
