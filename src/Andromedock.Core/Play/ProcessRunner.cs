using System.Diagnostics;

namespace Andromedock.Core.Play;

internal sealed record ProcessResult(int ExitCode, string Output)
{
    public bool Ok => ExitCode == 0;
}

internal static class ProcessRunner
{
    public const int TimedOut = -1000;

    public static ProcessStartInfo Info(string file, IEnumerable<string> args, IReadOnlyDictionary<string, string> environment, bool redirect)
    {
        var info = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = redirect, RedirectStandardError = redirect,
        };
        foreach (var (key, value) in environment) info.Environment[key] = value;
        return info;
    }

    public static async Task<ProcessResult> RunAsync(string file, IEnumerable<string> args,
        IReadOnlyDictionary<string, string> environment, TimeSpan timeout, CancellationToken cancel, bool redirect = true)
    {
        using var process = Process.Start(Info(file, args, environment, redirect))!;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(timeout);
        try
        {
            var output = redirect ? process.StandardOutput.ReadToEndAsync(limit.Token) : Task.FromResult("");
            var error = redirect ? process.StandardError.ReadToEndAsync(limit.Token) : Task.FromResult("");
            await process.WaitForExitAsync(limit.Token);
            return new ProcessResult(process.ExitCode, (await output + "\n" + await error).Trim());
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            cancel.ThrowIfCancellationRequested();
            return new ProcessResult(TimedOut, T("Zeitüberschreitung"));
        }
    }
}
