using System.Runtime.InteropServices;

namespace NordCore.Core;

/// <summary>Auflösungen, die der Hauptmonitor unterstützt.</summary>
public static class DisplayModes
{
    public static IReadOnlyList<(int Width, int Height)> Primary()
    {
        var sizes = new HashSet<(int, int)>();
        var mode = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>() };
        for (var i = 0; EnumDisplaySettings(null, i, ref mode); i++)
        {
            if (mode.Width >= 800 && mode.Height >= 600)
            {
                sizes.Add((mode.Width, mode.Height));
            }
        }

        return sizes.ToList();
    }

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string? device, int index, ref DevMode mode);

    // DEVMODEW, nur die benötigten Felder; die Gesamtgröße muss 220 Byte betragen.
    [StructLayout(LayoutKind.Explicit, Size = 220)]
    private struct DevMode
    {
        [FieldOffset(68)] public ushort Size;
        [FieldOffset(172)] public int Width;
        [FieldOffset(176)] public int Height;
    }
}
