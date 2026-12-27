using System.Runtime.CompilerServices;

namespace NordCore.Core.Tests;

internal static class TestLog
{
    // Tests dürfen nicht in das echte Protokoll des Nutzers schreiben.
    [ModuleInitializer]
    internal static void Redirect() => Log.CurrentFile = Path.Combine(Path.GetTempPath(), "nordcore-tests.log");
}
