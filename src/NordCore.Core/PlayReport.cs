using System.Text.Json.Serialization;

namespace NordCore.Core;

/// <summary>Eine Mod zum Zeitpunkt eines Spiels. Die Kennung ändert sich auch bei einer Neuinstallation.</summary>
public sealed record PlayedMod(string Id, string Name);

/// <param name="ModId">Die Mod, um die es geht. Sie lässt sich aus dem Bericht heraus ausschalten.</param>
public sealed record PlayFinding(string Text, bool IsProblem, string? ModId = null);

/// <summary>Was beim letzten Spiel aufgefallen ist.</summary>
public sealed record PlayReport(DateTime Started, DateTime Ended, bool Crashed, List<PlayFinding> Findings)
{
    [JsonIgnore]
    public bool HasProblems => Crashed || Findings.Any(finding => finding.IsProblem);

    /// <summary>Kürzere Spiele zählen nicht als Beweis, dass alles läuft.</summary>
    private static readonly TimeSpan GoodRun = TimeSpan.FromMinutes(1);

    [JsonIgnore]
    internal bool IsGood => !HasProblems && Ended - Started >= GoodRun;

    /// <param name="active">Die eingeschalteten Mods mit ihren SKSE-Erweiterungen.</param>
    /// <param name="lastGood">Mods des letzten Spiels ohne Probleme.</param>
    /// <param name="scripts">Was NordCores Teil im Spiel gemeldet hat.</param>
    /// <param name="expectsScripts">Er war eingesetzt, sofern eine Mod Skripte hat.</param>
    /// <param name="omitted">Erweiterungen, die NordCore weggelassen hat, weil sie nicht zur Spielversion passen.</param>
    internal static PlayReport Create(
        DateTime started, DateTime ended, IReadOnlyList<(Mod Mod, IReadOnlyList<SksePlugin> Plugins)> active,
        bool expectsSkse, SkseLog? skse, CrashInfo? crash, IReadOnlyList<PlayedMod>? lastGood,
        ScriptRuntime.Status? scripts = null, bool expectsScripts = false,
        IReadOnlyList<(Mod Mod, IReadOnlyList<string> Plugins)>? omitted = null)
    {
        var findings = new List<PlayFinding>();
        var crashed = crash is not null || skse?.Interrupted is not null;
        Mod? OwnerOf(string file) => active.LastOrDefault(item =>
            item.Mod.Files.Any(own => own.EndsWith("/" + file, StringComparison.OrdinalIgnoreCase) || own.Equals(file, StringComparison.OrdinalIgnoreCase))).Mod;

        if (skse?.Interrupted is { } interrupted)
        {
            var owner = active.FirstOrDefault(item => item.Plugins.Any(plugin => plugin.Data?.Name == interrupted)).Mod;
            findings.Add(new($"Skyrim ist abgestürzt, während SKSE „{owner?.Name ?? interrupted}“ geladen hat. Suche nach einer Ausgabe für deine Skyrim-Version oder schalte sie aus.", true, owner?.Id));
        }

        if (crash is not null)
        {
            AddCrash(findings, crash, OwnerOf);
        }

        if (crashed)
        {
            AddChanges(findings, active.Select(item => item.Mod).ToList(), lastGood);
        }

        // Findet ein Renderer keine passende Grafikkarte, beendet sich Skyrim schon vor dem Hauptmenü.
        if (ended - started < GameSession.ShortRun && active.Select(item => item.Mod).LastOrDefault(mod => mod.IsRenderer) is { } renderer)
        {
            findings.Add(new($"Skyrim war sofort wieder zu Ende. Vielleicht passt der Renderer aus „{renderer.Name}“ nicht zu deiner Grafikkarte oder ihrem Treiber. Schalte die Mod aus und versuche es noch einmal.", true, renderer.Id));
            return new PlayReport(started, ended, crashed, findings);
        }

        // Beendet sich das Spiel sofort wieder, sagt das leere Protokoll nichts über SKSE oder die Mods aus.
        if (!crashed && expectsSkse && ended - started < GameSession.ShortRun && (skse is null || skse.Plugins.Count == 0))
        {
            findings.Add(new("Skyrim wurde beendet, bevor SKSE etwas laden konnte. Oft war Steam noch nicht bereit. Starte es einfach noch einmal.", true));
            return new PlayReport(started, ended, crashed, findings);
        }

        if (skse is not null)
        {
            // Manche Mods legen Hilfsdateien in diesen Ordner. Dass SKSE sie übergeht, ist richtig so.
            foreach (var entry in skse.Plugins.Where(entry => entry.Problem is not null
                && (entry.HasVersionData || active.Any(item => item.Plugins.Any(plugin => plugin.Name.Equals(entry.File, StringComparison.OrdinalIgnoreCase))))))
            {
                var owner = OwnerOf(entry.File);
                findings.Add(new($"SKSE hat {entry.File}{(owner is null ? "" : $" aus „{owner.Name}“")} nicht geladen. {entry.Problem}", true, owner?.Id));
            }

            foreach (var (mod, plugins) in omitted ?? [])
            {
                findings.Add(new($"NordCore hat {string.Join(", ", plugins)} aus „{mod.Name}“ weggelassen. Diese Ausgabe ist nicht für deine Skyrim-Version gemacht.", true, mod.Id));
            }

            var loaded = skse.Plugins.Count(entry => entry.Problem is null);
            if (loaded > 0)
            {
                findings.Add(new(loaded == 1 ? "SKSE hat 1 Erweiterung richtig geladen." : $"SKSE hat {loaded} Erweiterungen richtig geladen.", false));
            }
            else if (skse.Plugins.Count == 0 && skse.Interrupted is null)
            {
                findings.Add(new("SKSE lief, aber keine Mod hatte eine Erweiterung dafür.", false));
            }
        }
        else if (expectsSkse)
        {
            findings.Add(new("Skyrim lief ohne SKSE. Mods, die es brauchen, haben deshalb nicht funktioniert.", true));
        }

        if (expectsScripts && active.Select(item => item.Mod).Where(mod => SkMod.HasScripts(mod.Files)).ToList() is { Count: > 0 } scripted)
        {
            var refused = skse?.Plugins.Any(entry => entry.Problem is not null && entry.File.Equals(ScriptRuntime.FileName, StringComparison.OrdinalIgnoreCase)) == true;
            var ran = skse is not null || (!expectsSkse && ended - started >= GameSession.ShortRun);
            AddScripts(findings, scripts, scripted, isMissing: ran && !crashed && !refused, startsItself: !expectsSkse);
        }

        return new PlayReport(started, ended, crashed, findings);
    }

    private static void AddScripts(List<PlayFinding> findings, ScriptRuntime.Status? scripts, List<Mod> mods, bool isMissing, bool startsItself)
    {
        if (scripts is null)
        {
            if (isMissing)
            {
                findings.Add(new($"NordCores Teil im Spiel hat sich nicht gemeldet. Mods mit Skripten oder Bildeffekten haben deshalb nicht funktioniert.{(startsItself ? " Sie laufen nur, wenn du Skyrim mit NordCore startest." : "")}", true));
            }

            return;
        }

        if (scripts.Problem is { } problem)
        {
            findings.Add(new(problem, true));
        }

        foreach (var script in scripts.Mods.Where(script => script.State == "failed"))
        {
            findings.Add(new($"„{script.Name}“ wurde nach einem Fehler angehalten. {script.Error}", true,
                mods.FirstOrDefault(mod => script.Id.Equals(mod.Package?.Id, StringComparison.OrdinalIgnoreCase))?.Id));
        }

        var running = scripts.Mods.Where(script => script.State == "running").Select(script => $"„{script.Name}“").ToList();
        if (running.Count > 0)
        {
            findings.Add(new($"Skripte ohne Fehler: {string.Join(", ", running)}.", false));
        }
    }

    private static void AddCrash(List<PlayFinding> findings, CrashInfo crash, Func<string, Mod?> ownerOf)
    {
        if (ScriptRuntime.FileName.Equals(crash.Module, StringComparison.OrdinalIgnoreCase))
        {
            findings.Add(new("Skyrim ist in NordCores eigenem Teil im Spiel abgestürzt. Er läuft nur mit, solange eine Mod mit Skripten eingeschaltet ist.", true));
            return;
        }

        var owner = crash.Module is null ? null : ownerOf(crash.Module);
        findings.Add(owner is not null
            ? new($"Skyrim ist in {crash.Module} aus „{owner.Name}“ abgestürzt. Diese Mod ist wahrscheinlich beteiligt.", true, owner.Id)
            : new(crash.Module is null || crash.Module.Equals("SkyrimSE.exe", StringComparison.OrdinalIgnoreCase)
                ? "Skyrim ist abgestürzt. Der Fehler trat im Spiel selbst auf, die Ursache kann trotzdem eine Mod sein."
                : $"Skyrim ist in {crash.Module} abgestürzt. Die Datei gehört zu keiner deiner Mods.", true));

        foreach (var mod in crash.Files.Select(ownerOf).OfType<Mod>().Where(mod => mod.Id != owner?.Id && !mod.IsTool).DistinctBy(mod => mod.Id).Take(3))
        {
            findings.Add(new($"„{mod.Name}“ kommt im Absturzbericht vor. Das ist ein Anhaltspunkt, aber kein Beweis.", true, mod.Id));
        }

        if (!crash.HasReport)
        {
            findings.Add(new("Genauere Hinweise liefert eine Mod wie „Crash Logger“, sofern es sie für deine Skyrim-Version gibt. NordCore wertet ihre Berichte aus.", false));
        }
    }

    private static void AddChanges(List<PlayFinding> findings, List<Mod> active, IReadOnlyList<PlayedMod>? lastGood)
    {
        if (lastGood is null)
        {
            return;
        }

        var added = active.Where(mod => lastGood.All(known => known.Id != mod.DeployId)).ToList();
        foreach (var mod in added.Take(5))
        {
            findings.Add(new($"„{mod.Name}“ ist seit dem letzten Spiel ohne Absturz neu oder geändert.", true, mod.Id));
        }

        if (added.Count > 5)
        {
            findings.Add(new($"Dazu kommen {added.Count - 5} weitere neue oder geänderte Mods.", true));
        }

        // Neu installierte haben eine andere Kennung, stehen aber schon oben.
        var removed = lastGood.Where(known => active.All(mod => mod.DeployId != known.Id && mod.Id != known.Id.Split('-')[0])).Select(known => $"„{known.Name}“").ToList();
        if (removed.Count > 0)
        {
            findings.Add(new($"Seit dem letzten Spiel ohne Absturz ausgeschaltet oder entfernt: {string.Join(", ", removed.Take(5))}{(removed.Count > 5 ? $" und {removed.Count - 5} weitere" : "")}. "
                + "Alte Spielstände können davon abhängen.", true));
        }
    }
}
