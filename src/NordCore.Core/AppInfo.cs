using System.Reflection;

namespace NordCore.Core;

/// <summary>Name und Version der Anwendung, zentral aus Directory.Build.props.</summary>
public static class AppInfo
{
    public const string Name = "NordCore";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "unbekannt";
}
