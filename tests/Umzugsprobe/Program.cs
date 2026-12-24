using Andromedock.Core.Play;
using Andromedock.Core.Runtime;

var backups = new DeviceBackup(new AndroidSdk(args[1], args[2], args[4]), AndroidProfile.Android14);
if (args[0] == "export")
{
    var backup = await backups.CreateAsync(BackupKind.Manual, DateTime.Now);
    await backups.ExportAsync(backup, args[3]);
    Console.WriteLine(new FileInfo(args[3]).Length);
}
else
{
    var backup = await backups.ImportAsync(args[3], DateTime.Now);
    await backups.RestoreAsync(backup, DateTime.Now);
    Console.WriteLine($"{backup.Kind} {backup.Bytes}");
}
