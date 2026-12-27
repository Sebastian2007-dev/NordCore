using System.Text.RegularExpressions;

namespace NordCore.Core;

/// <summary>Ein Hinweis zu einem Plugin, bei Plugin = null zum Spiel insgesamt.</summary>
public sealed record LoadOrderNote(string? Plugin, bool IsError, string Text, MissingFile? Missing = null);

/// <summary>Etwas, das ein Plugin braucht und das hier fehlt. Link führt zur Seite der Mod.</summary>
public sealed record MissingFile(string File, string Name, string? Link);

/// <summary>Eine eigene Regel: Plugin lädt nach After.</summary>
public sealed record OwnOrderRule(string Plugin, string After);

/// <summary>Die Reihenfolge, in der Skyrim die Plugins der Mods lädt. HasRules ist false, solange die Regelliste fehlt.</summary>
public sealed record LoadOrder(IReadOnlyList<string> Plugins, IReadOnlyList<LoadOrderNote> Notes, bool HasRules)
{
    // Diese Werkzeuge bringt NordCore mit oder ersetzt sie, sie liegen absichtlich nicht im Spielordner.
    private static readonly Regex OwnTools = new(
        @"^(calientetools/bodyslide/bodyslide( x64)?\.exe|tools/generatefnis_for_users/.*|nemesis_engine/.*\.exe)$", RegexOptions.IgnoreCase);

    /// <param name="plugins">In der Reihenfolge der Mods.</param>
    /// <param name="fileOf">Wo das Plugin liegt.</param>
    internal static LoadOrder Create(IReadOnlyList<ModPlugin> plugins, LoadOrderRules? rules, RuleContext context, Func<string, string> fileOf,
        IReadOnlyList<OwnOrderRule>? own = null)
    {
        if (rules is null && own is not { Count: > 0 })
        {
            return new LoadOrder(PluginList.Sort(plugins), [], false);
        }

        // Bei gleichen Namen liegt nur ein Plugin im Spielordner.
        plugins = plugins.DistinctBy(plugin => plugin.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var known = rules ?? new LoadOrderRules();
        var rejected = new List<OwnOrderRule>();
        var order = PluginSorter.Sort(plugins, known, context, plugin => PluginContent.Read(fileOf(plugin.Name), plugin), own, rejected.Add);
        var notes = NotesOf(null, known.Globals, context)
            .Concat(order.SelectMany(plugin => NotesOf(plugin, known.For(plugin), context, fileOf(plugin))))
            .Concat(rejected.Select(rule => new LoadOrderNote(rule.Plugin, false, RejectionOf(rule)))).Distinct().ToList();
        return new LoadOrder(order, notes, rules is not null);
    }

    internal static string RejectionOf(OwnOrderRule rule) => $"Deine Regel „nach {rule.After} laden“ geht nicht, weil {rule.After} selbst erst nach {rule.Plugin} laden darf.";

    private static IEnumerable<LoadOrderNote> NotesOf(string plugin, PluginRules rules, RuleContext context, string file)
    {
        foreach (var needed in rules.Requires.Where(item => !IsPresent(item, context) && !OwnTools.IsMatch(item.Name) && context.IsTrue(item.Condition)))
        {
            yield return new LoadOrderNote(plugin, true, $"Braucht {NameOf(needed)}, das hier fehlt.", new MissingFile(needed.Name, needed.Display ?? needed.Name, needed.Link));
        }

        foreach (var other in rules.Conflicts.Where(item => IsPresent(item, context) && context.IsTrue(item.Condition)))
        {
            yield return new LoadOrderNote(plugin, true, $"Verträgt sich nicht mit {NameOf(other)}.");
        }

        foreach (var note in NotesOf(plugin, rules.Messages, context))
        {
            yield return note;
        }

        if (rules.Dirty.Count > 0 && RuleCondition.ChecksumOf(file) is var checksum
            && rules.Dirty.Any(dirty => dirty.Checksum == checksum && context.IsTrue(dirty.Condition)))
        {
            yield return new LoadOrderNote(plugin, false,
                "Enthält überflüssige oder gelöschte Einträge, die andere Mods stören können. Erfahrene können es mit SSEEdit säubern.");
        }
    }

    // "say" sind allgemeine Tipps. Sie würden die wichtigen Hinweise zudecken.
    private static IEnumerable<LoadOrderNote> NotesOf(string? plugin, IEnumerable<RuleMessage> messages, RuleContext context) => messages
        .Where(message => message.Kind is "warn" or "error" && context.IsTrue(message.Condition))
        .Select(message => new LoadOrderNote(plugin, message.Kind == "error", message.Text));

    // Ausgeschaltete Plugins wirken nicht, auch wenn sie im Spielordner liegen.
    private static bool IsPresent(RuleFile file, RuleContext context) =>
        (ModAnalysis.IsPlugin(file.Name) ? context.Active.Contains(file.Name) : context.Exists(file.Name)) && context.IsTrue(file.Constraint);

    private static string NameOf(RuleFile file) => file.Display is null || file.Display.Contains(file.Name) ? file.Display ?? file.Name : $"{file.Display} ({file.Name})";
}
