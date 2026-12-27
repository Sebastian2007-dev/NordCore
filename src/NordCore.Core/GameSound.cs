using System.Runtime.InteropServices;

namespace NordCore.Core;

/// <summary>Schaltet einzelne Programme stumm, so wie der Lautstärkemixer von Windows. Anderer Ton läuft weiter.</summary>
public static class GameSound
{
    private static readonly Guid DeviceEnumeratorId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static bool _errorLogged;

    /// <summary>Liefert true, wenn eines der Programme schon Ton angemeldet hatte und umgestellt ist.</summary>
    public static bool SetMuted(IReadOnlyCollection<int> processIds, bool muted)
    {
        if (processIds.Count == 0)
        {
            return false;
        }

        try
        {
            var found = false;
            var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(DeviceEnumeratorId)!)!;
            Check(enumerator.EnumAudioEndpoints(0, 1, out var devices));
            Check(devices.GetCount(out var deviceCount));
            for (uint i = 0; i < deviceCount; i++)
            {
                Check(devices.Item(i, out var device));
                var id = typeof(IAudioSessionManager2).GUID;
                Check(device.Activate(ref id, 23, 0, out var manager));
                Check(((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions));
                Check(sessions.GetCount(out var sessionCount));
                for (var j = 0; j < sessionCount; j++)
                {
                    Check(sessions.GetSession(j, out var session));
                    if (session is IAudioSessionControl2 control
                        && control.GetProcessId(out var process) >= 0
                        && processIds.Contains((int)process))
                    {
                        var context = Guid.Empty;
                        Check(((ISimpleAudioVolume)session).SetMute(muted, ref context));
                        found = true;
                    }
                }
            }

            return found;
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            // Etwa wenn gerade ein Kopfhörer abgezogen wird. Der nächste Versuch folgt gleich.
            if (!_errorLogged)
            {
                _errorLogged = true;
                Log.Write($"Spielton nicht umgestellt: {e.Message}");
            }

            return false;
        }
    }

    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint stateMask, out IMMDeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, uint context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(nint session, uint flags, out nint control);
        [PreserveSig] int GetSimpleAudioVolume(nint session, uint flags, out nint volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    // Nur GetProcessId wird benutzt; die übrigen Einträge halten die Reihenfolge der Schnittstelle ein.
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out nint name);
        [PreserveSig] int SetDisplayName(nint name, nint context);
        [PreserveSig] int GetIconPath(out nint path);
        [PreserveSig] int SetIconPath(nint path, nint context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(nint group, nint context);
        [PreserveSig] int RegisterAudioSessionNotification(nint events);
        [PreserveSig] int UnregisterAudioSessionNotification(nint events);
        [PreserveSig] int GetSessionIdentifier(out nint id);
        [PreserveSig] int GetSessionInstanceIdentifier(out nint id);
        [PreserveSig] int GetProcessId(out uint process);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, ref Guid context);
    }
}
