namespace Andromedock.Tests;

/// <summary>Meldet sofort. Progress von .NET täte es erst irgendwann später.</summary>
internal sealed class Direct(Action<double> report) : IProgress<double>
{
    public void Report(double value) => report(value);
}

internal sealed class DirectText(Action<string> report) : IProgress<string>
{
    public void Report(string value) => report(value);
}
