using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NordCore.App;

/// <summary>Dunkle Windows-Titelleiste passend zum Theme.</summary>
internal static class DarkTitleBar
{
    private const int UseImmersiveDarkMode = 20;

    public static void Apply(Window window) => window.SourceInitialized += (_, _) =>
    {
        // Ältere Windows-Versionen kennen das Attribut nicht; dann bleibt die Leiste hell.
        var enabled = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, UseImmersiveDarkMode, ref enabled, sizeof(int));
    };

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
