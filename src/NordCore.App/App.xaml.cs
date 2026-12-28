using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Windows;
using NordCore.Core;

namespace NordCore.App;

public partial class App : Application
{
    // Je Windows-Konto läuft NordCore nur einmal. Ein weiterer Start gibt seinen Nexus-Link oder seine .skmod-Datei weiter.
    private static readonly string InstanceName = $"NordCore-{System.Security.Principal.WindowsIdentity.GetCurrent().User}";
    private const int MaxMessage = 4096;
    private const int AnyProcess = -1;

    private Mutex? _instance;

    static App() => SmoothScroll.Register();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var link = e.Args.FirstOrDefault(argument => argument.StartsWith("nxm:", StringComparison.OrdinalIgnoreCase))
            ?? (e.Args.FirstOrDefault(SkMod.IsPackage) is { } package ? Path.GetFullPath(package) : null);
        _instance = new Mutex(false, @"Local\" + InstanceName, out var first);
        if (!first)
        {
            Send(link ?? "");
            Shutdown();
            return;
        }

        var window = new MainWindow(NexusService.Open(Environment.ProcessPath!));
        SkMod.Register(Environment.ProcessPath!);
        MainWindow = window;
        window.Show();
        if (link is not null)
        {
            // Erst muss Skyrim gefunden sein, sonst lässt sich das Download-Fenster nicht öffnen.
            Dispatcher.BeginInvoke(() => window.Receive(link), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        _ = Listen(window);
    }

    private static void Send(string message)
    {
        try
        {
            // Sonst dürfte das offene Fenster nicht nach vorn kommen.
            AllowSetForegroundWindow(AnyProcess);
            using var pipe = new NamedPipeClientStream(".", InstanceName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            pipe.Connect(3000);
            pipe.Write(System.Text.Encoding.UTF8.GetBytes(message));
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException)
        {
            Log.Write($"Das offene NordCore antwortet nicht: {e.Message}");
        }
    }

    private static async Task Listen(MainWindow window)
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(
                    InstanceName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync();
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var buffer = new byte[MaxMessage];
                var count = await pipe.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, limit.Token);
                window.Receive(count == 0 ? null : System.Text.Encoding.UTF8.GetString(buffer, 0, count));
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException)
            {
                Log.Write($"Weiterer Start nicht verstanden: {e.Message}");
                await Task.Delay(1000);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
