using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Startet Skyrim mit NordCores Spielteil, ohne SKSE. Das Spiel beginnt angehalten, lädt den Spielteil und läuft erst dann los.
/// So arbeitet auch SKSE. Am Programm auf der Festplatte ändert sich nichts.
/// </summary>
internal static class RuntimeStarter
{
    /// <summary>Daran erkennt der Spielteil, dass er sich selbst einklinken soll (engine.rs).</summary>
    public const string Marker = "NORDCORE_START";

    private const uint Suspended = 0x4;
    private const uint UnicodeEnvironment = 0x400;
    private const uint NoConsole = 0x0800_0000;
    private const uint CommitAndReserve = 0x3000;
    private const uint ReadWrite = 0x4;
    private const uint Timeout = 60_000;

    /// <summary>Liefert null bei Erfolg, sonst eine verständliche Fehlermeldung. Dann läuft auch kein Spiel.</summary>
    public static string? Start(ProcessStartInfo info, string runtime)
    {
        // Ohne den Spielteil zu spielen wäre schlimmer als gar nicht: Beim nächsten Speichern fehlte, was sich Mods gemerkt haben.
        if (!File.Exists(runtime))
        {
            return "Skyrim wurde nicht gestartet: NordCores Spielteil fehlt im Spielordner. Manche Virenschutzprogramme entfernen ihn.";
        }

        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var environment = string.Concat(info.Environment.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => $"{entry.Key}={entry.Value}\0")) + "\0\0";
        if (!CreateProcess(info.FileName, new StringBuilder($"\"{info.FileName}\" {info.Arguments}".TrimEnd()), 0, 0, false,
            Suspended | UnicodeEnvironment | NoConsole, environment.ToCharArray(), info.WorkingDirectory, ref startup, out var process))
        {
            return Failed(info, new Win32Exception());
        }

        try
        {
            Load(process.Process, runtime);
            if (ResumeThread(process.Thread) == uint.MaxValue)
            {
                throw new Win32Exception();
            }

            Log.Write($"Start mit eigenem Spielteil: {info.FileName}");
            return null;
        }
        catch (Win32Exception e)
        {
            TerminateProcess(process.Process, 1);
            return Failed(info, e);
        }
        finally
        {
            CloseHandle(process.Thread);
            CloseHandle(process.Process);
        }
    }

    private static string Failed(ProcessStartInfo info, Win32Exception e)
    {
        Log.Write($"Start mit eigenem Spielteil fehlgeschlagen: {info.FileName}: {e}");
        return $"Skyrim wurde nicht gestartet, weil NordCores Spielteil nicht geladen werden konnte: {e.Message} Oft blockiert das ein Virenschutz.";
    }

    // Lässt das angehaltene Spiel selbst LoadLibraryW aufrufen. Windows legt kernel32 in jedem Prozess an dieselbe Stelle.
    private static void Load(nint process, string runtime)
    {
        var path = Encoding.Unicode.GetBytes(Path.GetFullPath(runtime) + "\0");
        var load = NativeLibrary.GetExport(NativeLibrary.Load("kernel32.dll"), "LoadLibraryW");
        var target = VirtualAllocEx(process, 0, (nuint)path.Length, CommitAndReserve, ReadWrite);
        if (target == 0 || !WriteProcessMemory(process, target, path, (nuint)path.Length, out _))
        {
            throw new Win32Exception();
        }

        var thread = CreateRemoteThread(process, 0, 0, load, target, 0, out _);
        if (thread == 0)
        {
            throw new Win32Exception();
        }

        try
        {
            if (WaitForSingleObject(thread, Timeout) != 0)
            {
                throw new Win32Exception(1460);
            }

            if (!GetExitCodeThread(thread, out var module) || module == 0)
            {
                throw new Win32Exception(1114);
            }
        }
        finally
        {
            CloseHandle(thread);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        private readonly nint _reserved, _desktop, _title;
        private readonly int _x, _y, _width, _height, _columns, _rows, _fill, _flags;
        private readonly short _show, _extra;
        private readonly nint _more, _input, _output, _error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct ProcessInfo
    {
        public readonly nint Process, Thread;
        private readonly int _processId, _threadId;
    }

    [DllImport("kernel32", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string program, StringBuilder command, nint processSecurity, nint threadSecurity,
        bool inherit, uint flags, char[] environment, string folder, ref StartupInfo startup, out ProcessInfo process);

    [DllImport("kernel32", SetLastError = true)]
    private static extern nint VirtualAllocEx(nint process, nint address, nuint length, uint kind, uint protection);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool WriteProcessMemory(nint process, nint address, byte[] data, nuint length, out nuint written);

    [DllImport("kernel32", SetLastError = true)]
    private static extern nint CreateRemoteThread(nint process, nint security, nuint stack, nint start, nint argument, uint flags, out uint id);

    [DllImport("kernel32", SetLastError = true)]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool GetExitCodeThread(nint thread, out uint code);

    [DllImport("kernel32", SetLastError = true)]
    private static extern uint ResumeThread(nint thread);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool TerminateProcess(nint process, uint code);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool CloseHandle(nint handle);
}
