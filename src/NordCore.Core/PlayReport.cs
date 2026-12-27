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
    internal static PlayReport Create(
        DateTime started, DateTime ended, IReadOnlyList<(Mod Mod, IReadOnlyList<SksePlugin> Plugins)> active,
        bool expectsSkse, SkseLog? skse, CrashInfo? crash, IReadOnlyList<PlayedMod>? lastGood)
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

        if (skse is not null)
        {
            // Manche Mods legen Hilfsdateien in diesen Ordner. Dass SKSE sie übergeht, ist richtig so.
            foreach (var entry in skse.Plugins.Where(entry => entry.Problem is not null
                && (entry.HasVersionData || active.Any(item => item.Plugins.Any(plugin => plugin.Name.Equals(entry.File, StringComparison.OrdinalIgnoreCase))))))
            {
                var owner = OwnerOf(entry.File);
                findings.Add(new($"SKSE hat {entry.File}{(owner is null ? "" : $" aus „{owner.Name}“")} nicht geladen. {entry.Problem}", true, owner?.Id));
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

        return new PlayReport(started, ended, crashed, findings);
    }

    private static void AddCrash(List<PlayFinding> findings, CrashInfo crash, Func<string, Mod?> ownerOf)
    {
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
