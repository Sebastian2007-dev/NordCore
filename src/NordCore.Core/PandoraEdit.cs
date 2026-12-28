namespace NordCore.Core;

internal enum EditKind { Replace, Insert, Append, Remove }

/// <summary>Eine Änderung im Format von Pandora: Der Pfad „#2521/contactEvent/Element0/id“ nennt die Stelle, darin steht der neue Inhalt.</summary>
/// <param name="Path">Alles hinter der Nummer des Objekts.</param>
/// <param name="Skip">Ab diesem Zeichen wird im Text gesucht oder eingefügt. Null, wenn es um ganze Einträge geht.</param>
internal sealed record PandoraEdit(EditKind Kind, string Id, string[] Path, PatchNode Content, int? Skip)
{
    /// <summary>Liest eine Datei. Heraus kommen neue Objekte und Änderungen, nach Objekten geordnet.</summary>
    /// <exception cref="InvalidDataException">Die Datei ist beschädigt.</exception>
    public static IEnumerable<(string Id, string Class, PatchNode? New, List<PandoraEdit>? Edits)> Read(string content)
    {
        var added = new List<PatchNode>();
        var edits = new List<PandoraEdit>();
        var lines = content.ReplaceLineEndings("\n").TrimStart('\uFEFF').Split('\n').Select(line => (line, -1)).ToList();
        Collect(PatchText.Read(lines), null);
        return added.Select(node => (node.Name, node.Class, (PatchNode?)node, (List<PandoraEdit>?)null))
            .Concat(edits.GroupBy(edit => edit.Id).Select(group => (group.Key, "", (PatchNode?)null, (List<PandoraEdit>?)[.. group])));

        // Die Art steht entweder an der Änderung selbst oder an einem Element, das mehrere umschließt.
        void Collect(List<PatchNode> nodes, EditKind? around)
        {
            foreach (var node in nodes)
            {
                var own = Enum.TryParse<EditKind>(node.Tag, ignoreCase: true, out var kind) ? kind : around;
                if (own is not null && node.HasPath)
                {
                    Add(own.Value, node);
                }
                else
                {
                    Collect(node.Items, own);
                }
            }
        }

        void Add(EditKind kind, PatchNode node)
        {
            var path = node.Name.Trim().Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            if (path.Length == 0 && kind is EditKind.Insert or EditKind.Append)
            {
                added.AddRange(node.Items.Where(item => item.Tag == "hkobject"));
            }
            else if (path.Length > 1)
            {
                edits.Add(new PandoraEdit(kind, path[0], path[1..], node, node.Skip));
            }
            else
            {
                throw new InvalidDataException($"Der Pfad „{node.Name}“ ist unvollständig.");
            }
        }
    }
}
