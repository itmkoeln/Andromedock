namespace Andromedock.Core.Apk;

/// <summary>Die Datei ist kein lesbares Android-Paket. Die Meldung ist für Nutzer gedacht.</summary>
public sealed class ApkFormatException(string message, Exception? inner = null) : Exception(message, inner);
