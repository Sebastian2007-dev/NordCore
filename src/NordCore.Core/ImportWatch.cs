using System.Globalization;

namespace NordCore.Core;

/// <summary>Was das Import-Fenster gerade zeigt. Share ist null, solange sich kein Anteil nennen lässt.</summary>
public sealed record ImportStatus(string Step, double? Share, string Amount, string Time, string File, string Patience)
{
    /// <summary>Ab dem Einsetzen ins Spiel läuft der Import zu Ende, damit nichts halb fertig bleibt.</summary>
    public bool CanCancel { get; init; } = true;
}

/// <summary>Merkt sich den letzten Stand eines Imports und macht daraus verständliche Texte.</summary>
public sealed class ImportWatch : IProgress<ImportProgress>
{
    private const long LargeMod = 2L << 30;
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(20);

    // Erst nach etwas Zeit ist das Tempo aussagekräftig.
    private static readonly TimeSpan Warmup = TimeSpan.FromSeconds(5);

    // Die Oberfläche ist deutsch, also auch die Zahlen, selbst auf einem englischen Windows.
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    private readonly Lock _guard = new();
    private readonly DateTime _start;
    private volatile ImportProgress? _last;
    private ImportProgress? _shown;
    private DateTime _changed;
    private DateTime _stepStart;
    private double? _remaining;
    private DateTime _estimated;

    private readonly Func<(int Done, int Total)?>? _deploy;
    private (int Done, int Total)? _deployed;

    /// <param name="deploy">Wie viele Dateien gerade im Spiel ausgetauscht sind.</param>
    public ImportWatch(Func<(int Done, int Total)?>? deploy = null) : this(DateTime.UtcNow, deploy)
    {
    }

    internal ImportWatch(DateTime start, Func<(int Done, int Total)?>? deploy = null)
    {
        _start = _changed = _stepStart = start;
        _deploy = deploy;
    }

    // Kommt von mehreren Kernen zugleich, deshalb zählt nur der höchste Stand.
    public void Report(ImportProgress value)
    {
        // Prüfen und Merken gehören zusammen, sonst gewinnt ein älterer Stand.
        lock (_guard)
        {
            if (_last is not { } last || value.Step > last.Step || (value.Step == last.Step && value.Done >= last.Done))
            {
                _last = value;
            }
        }
    }

    public ImportStatus Read(DateTime now)
    {
        var last = _last;
        if (last != _shown)
        {
            if (last?.Step != _shown?.Step)
            {
                _stepStart = _shown is null ? _start : now;
                _remaining = null;
            }

            _shown = last;
            _changed = now;
        }

        var running = $"Läuft seit {Clock(now - _start)}";
        if (last is null)
        {
            return new ImportStatus("Archiv wird geöffnet …", null, "", running, "", PatienceOf(null, now));
        }

        if (last.Step >= ImportStep.Finish)
        {
            return ReadEnd(last, running, now);
        }

        // Nie 100 Prozent zeigen, solange noch gearbeitet wird.
        var percent = Math.Min(99, (int)(last.Share * 100));
        var files = $"Datei {CountOf(last.Files, last.FileCount)}";
        return new ImportStatus(
            last.Step == ImportStep.Extract ? $"Wird entpackt: {percent} %" : $"Wird geprüft und angepasst: {percent} %",
            last.Share,
            last.Step == ImportStep.Extract ? $"{SizeOf(last.Done)} von {SizeOf(last.Total)}  ·  {files}" : files,
            running + Remaining(last, now),
            last.File.Replace('/', '\\'),
            PatienceOf(last, now));
    }

    private ImportStatus ReadEnd(ImportProgress last, string running, DateTime now)
    {
        var deployed = last.Step == ImportStep.Finish ? _deploy?.Invoke() : null;
        if (deployed != _deployed)
        {
            _deployed = deployed;
            _changed = now;
        }

        if (deployed is not { } files)
        {
            var step = last.Step == ImportStep.Clean ? "Alte Fassung wird gelöscht …" : "Wird abgeschlossen …";
            return new ImportStatus(step, null, "", running, "", PatienceOf(last, now)) { CanCancel = false };
        }

        var share = Math.Clamp((double)files.Done / files.Total, 0, 1);
        return new ImportStatus(
            $"Dateien im Spiel werden ausgetauscht: {Math.Min(99, (int)(share * 100))} %", share,
            CountOf(files.Done, files.Total), running, "", PatienceOf(last, now)) { CanCancel = false };
    }

    private string Remaining(ImportProgress last, DateTime now)
    {
        // Nur alle paar Sekunden neu schätzen, sonst springt die Angabe.
        var elapsed = now - _stepStart;
        if (elapsed >= Warmup && last.Share > 0.01 && (_remaining is null || now - _estimated >= Warmup))
        {
            _remaining = elapsed.TotalSeconds / last.Share * (1 - last.Share);
            _estimated = now;
        }

        return _remaining switch
        {
            null => "",
            < 60 => "  ·  noch unter einer Minute",
            < 90 => "  ·  noch etwa eine Minute",
            { } seconds => $"  ·  noch etwa {Math.Round(seconds / 60)} Minuten",
        };
    }

    private string PatienceOf(ImportProgress? last, DateTime now)
    {
        if (last is { Step: >= ImportStep.Finish })
        {
            return last.FileCount < 5000 && now - _changed < Quiet ? "" : "Bei vielen Dateien dauert dieser letzte Schritt etwas. Lass NordCore bitte geöffnet.";
        }

        if (now - _changed >= Quiet)
        {
            return $"Seit {Clock(now - _changed)} nichts Neues. Wahrscheinlich ist dein PC gerade stark ausgelastet, etwa durch den Virenschutz. "
                + "Du kannst weiter warten oder abbrechen, dabei geht nichts kaputt.";
        }

        return last is { Step: ImportStep.Extract, Total: >= LargeMod }
            ? "Diese Mod ist sehr groß, das kann einige Minuten dauern. Du kannst nebenbei etwas anderes machen, NordCore muss nur geöffnet bleiben."
            : "";
    }

    public static string Clock(TimeSpan time) => time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time:mm\\:ss}" : $"{(int)time.TotalMinutes}:{time:ss}";

    public static string CountOf(int done, int total) => string.Create(German, $"{done:N0} von {total:N0}");

    public static string SizeOf(long bytes) => bytes switch
    {
        < 100 * 1024 => "unter 0,1 MB",
        < 1L << 30 => string.Create(German, $"{bytes / 1048576.0:0.#} MB"),
        _ => string.Create(German, $"{bytes / 1073741824.0:0.0} GB"),
    };
}
