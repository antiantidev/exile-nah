using LibBundle3.Nodes;
using PoeRedux.Helpers;
using System.Text.Json.Nodes;

namespace PoeRedux.Patches;

/// <summary>
/// A patch that changes every file of some types under one folder, except in the folders it keeps and in the folders
/// another patch sweeps (<see cref="Excluded"/>).
/// A kept entry is a path prefix: "a/boss" keeps a/boss/x.pet and also a/boss_room/x.pet. Before this was
/// configurable, that wider match kept a few more dangerous effects visible (maven_orb under maven, evil_red
/// under evil), so it stays.
/// </summary>
public abstract class FolderSweepPatch : IPatch, IPatchSettings
{
    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }

    /// <summary>Folder the patch walks, lowercase and '/'-separated.</summary>
    public abstract string Root { get; }

    public abstract IReadOnlyList<string> Extensions { get; }

    /// <summary>Folders under <see cref="Root"/> that another patch sweeps: never changed by this one.</summary>
    public virtual IReadOnlyList<string> Excluded => [];

    /// <summary>Kept folders out of the box: where the effect is the warning, such as boss attacks and dangerous ground.</summary>
    public abstract IReadOnlyList<string> DefaultKept { get; }

    /// <summary>Folders left as they are.</summary>
    public SortedSet<string> Kept { get; } = new(StringComparer.Ordinal);

    // Field initializers of a derived class run before this constructor, so DefaultKept is already set.
    protected FolderSweepPatch() => ResetSettings();

    /// <summary>The new content of <paramref name="file"/>.</summary>
    protected abstract FileTransform TransformFor(string name);

    public void Collect(DirectoryNode root, PatchPlan plan)
    {
        if (GameTree.FindDirectory(root, Root) is { } dir)
            Sweep(dir, Root, plan, new PrefixMatcher(Kept.Concat(Excluded)));
    }

    // Walks a folder; a kept or excluded folder is skipped whole, without looking at its files.
    private void Sweep(DirectoryNode dir, string path, PatchPlan plan, PrefixMatcher skipped)
    {
        foreach (var node in dir.Children)
        {
            var nodePath = path + "/" + node.Name;
            if (skipped.Matches(nodePath))
                continue;
            if (node is DirectoryNode child)
                Sweep(child, nodePath, plan, skipped);
            else if (node is FileNode file && Extensions.Any(ext => file.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                plan.Add(file, TransformFor(file.Name));
        }
    }

    internal void CollectCached(LibBundle3.Index index, IEnumerable<string> paths, PatchPlan plan)
    {
        var skipped = new PrefixMatcher(Kept.Concat(Excluded));
        var prefix = Root + "/";
        foreach (var path in paths)
        {
            if (!path.StartsWith(prefix, StringComparison.Ordinal) || skipped.Matches(path)) continue;
            if (!Extensions.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase))) continue;
            if (!index.TryGetFile(path, out var record)) throw new InvalidDataException("Cached game path no longer exists.");
            plan.Add(record, TransformFor(Path.GetFileName(path)), path);
        }
    }

    // A trie preserves the existing ordinal prefix semantics, including prefixes ending within a filename.
    // Build it for each collection because retained paths can change in patch settings.
    private sealed class PrefixMatcher
    {
        private sealed class Node
        {
            public Dictionary<char, Node> Children { get; } = [];
            public bool Terminal;
        }

        private readonly Node _root = new();
        public PrefixMatcher(IEnumerable<string> prefixes)
        {
            foreach (var prefix in prefixes)
            {
                var node = _root;
                foreach (var c in prefix)
                {
                    if (!node.Children.TryGetValue(c, out var child)) node.Children[c] = child = new Node();
                    node = child;
                }
                node.Terminal = true;
            }
        }

        public bool Matches(string path)
        {
            var node = _root;
            if (node.Terminal) return true;
            foreach (var c in path)
            {
                if (!node.Children.TryGetValue(c, out node!)) return false;
                if (node.Terminal) return true;
            }
            return false;
        }
    }

    public JsonObject? SaveSettings()
    {
        var defaults = DefaultKept.ToHashSet(StringComparer.Ordinal);
        var added = Kept.Where(k => !defaults.Contains(k)).Select(k => (JsonNode?)k).ToArray();
        var removed = DefaultKept.Where(k => !Kept.Contains(k)).Select(k => (JsonNode?)k).ToArray();
        if (added.Length == 0 && removed.Length == 0)
            return null;
        var settings = new JsonObject();
        if (added.Length > 0) settings["keep"] = new JsonArray(added);
        if (removed.Length > 0) settings["dontKeep"] = new JsonArray(removed);
        return settings;
    }

    public void LoadSettings(JsonObject settings)
    {
        ResetSettings();
        foreach (var path in Strings(settings["keep"]))
        {
            if (path.StartsWith(Root + "/", StringComparison.Ordinal))
                Kept.Add(path);
        }
        foreach (var path in Strings(settings["dontKeep"]))
            Kept.Remove(path);
    }

    public void ResetSettings()
    {
        Kept.Clear();
        foreach (var path in DefaultKept)
            Kept.Add(path);
    }

    private static IEnumerable<string> Strings(JsonNode? node) =>
        node is JsonArray array
            ? array.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>()
            : [];
}
