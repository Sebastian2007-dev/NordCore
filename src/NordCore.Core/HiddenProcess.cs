using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace NordCore.Core;

/// <summary>
/// Startet ein Programm auf einem eigenen, unsichtbaren Windows-Desktop. Seine Fenster erscheinen auf keinem
/// Bildschirm. Endet NordCore oder wird abgebrochen, endet auch das Programm mit allem, was es gestartet hat.
/// </summary>
internal static class HiddenProcess
{
    private const uint WaitTimeout = 258;

    /// <exception cref="TimeoutException">Das Programm wurde nicht rechtzeitig fertig und deshalb beendet.</exception>
    public static int Run(string program, IEnumerable<string> arguments, string folder, TimeSpan timeout, CancellationToken cancel = default)
    {
        var name = $"NordCore-{Guid.NewGuid():N}";
        nint desktop = 0, job = 0;
        var process = default(ProcessInfo);
        try
        {
            desktop = Check(CreateDesktop(name, 0, 0, 0, 0x10000000, 0));
            job = Check(CreateJobObject(0, null));
            var limits = new JobLimits { Flags = 0x2000 };
            Check(SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<JobLimits>()) ? 1 : 0);

            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Desktop = name };
            var command = new StringBuilder(string.Join(' ', arguments.Prepend(program).Select(Quote)));
            // Angehalten starten, damit es schon vor seiner ersten Anweisung zur Gruppe gehört. Ohne Konsolenfenster.
            Check(CreateProcess(program, command, 0, 0, false, 0x08000004, 0, folder, ref startup, out process) ? 1 : 0);
            if (!AssignProcessToJobObject(job, process.Process))
            {
                var error = new Win32Exception();
                TerminateProcess(process.Process, 1);
                throw error;
            }

            ResumeThread(process.Thread);
            var end = DateTime.UtcNow + timeout;
            while (WaitForSingleObject(process.Process, 200) == WaitTimeout)
            {
                cancel.ThrowIfCancellationRequested();
                if (DateTime.UtcNow > end)
                {
                    throw new TimeoutException($"{Path.GetFileName(program)} wurde nicht rechtzeitig fertig.");
                }
            }

            GetExitCodeProcess(process.Process, out var code);
            return code;
        }
        finally
        {
            if (job != 0)
            {
                TerminateJobObject(job, 1);
            }

            if (process.Process != 0)
            {
                // Erst wenn es wirklich beendet ist, sind seine Dateien frei.
                WaitForSingleObject(process.Process, 5000);
            }

            foreach (var handle in new[] { process.Thread, process.Process, job }.Where(handle => handle != 0))
            {
                CloseHandle(handle);
            }

            if (desktop != 0)
            {
                CloseDesktop(desktop);
            }
        }
    }

    // Ein Schrägstrich am Ende würde sonst das schließende Anführungszeichen aufheben.
    private static string Quote(string text) => text.Contains('"')
        ? throw new ArgumentException("Anführungszeichen sind hier nicht erlaubt.", nameof(text))
        : $"\"{text}{(text.EndsWith('\\') ? "\\" : "")}\"";

    private static nint Check(nint result) => result != 0 ? result : throw new Win32Exception();

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public nint Reserved2, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobLimits
    {
        public long ProcessTime, JobTime;
        public uint Flags;
        public nuint MinimumSet, MaximumSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint Priority, Scheduling;
        public ulong ReadCount, WriteCount, OtherCount, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
    }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, nint device, nint mode, int flags, uint access, nint security);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    [DllImport("kernel32.dll", EntryPoint = "CreateJobObjectW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateJobObject(nint security, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(nint job, int type, ref JobLimits limits, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(nint job, nint process);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateJobObject(nint job, uint code);

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(
        string program, StringBuilder command, nint processSecurity, nint threadSecurity, bool inherit, uint flags,
        nint environment, string folder, ref StartupInfo startup, out ProcessInfo process);

    [DllImport("kernel32.dll")]
    private static extern uint ResumeThread(nint thread);

    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(nint process, out int code);

    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(nint process, uint code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}
