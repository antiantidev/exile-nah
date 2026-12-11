using LibBundle3.Nodes;
using LibBundle3.Records;
using ExileNah.Patches;

namespace ExileNah.Services;

/// <summary>Builds the same directory tree as LibBundle3 using ordinal path sorting.</summary>
public static class IndexTreeBuilder
{
    private sealed class Directory(string name, DirectoryNode? parent) : DirectoryNode(name, parent);
    private sealed class File(FileRecord record, DirectoryNode parent) : FileNode(record, parent);

    /// <summary>Returns null for unsupported patch types so callers can safely use the full tree.</summary>
    public static HashSet<string>? RequiredExtensions(IReadOnlyList<IPatch> patches)
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var patch in patches)
        {
            // Only exact built-in implementations opt in; an unfamiliar subclass may read other formats.
            var type = patch.GetType();
            if (type != typeof(Camera) && type != typeof(Minimap) && type != typeof(ColorMods)
                && type != typeof(MonsterIcons) && type != typeof(AtlasFog) && type != typeof(MonsterHP)
                && type != typeof(Shadow) && type != typeof(Light) && type != typeof(EnvironmentLayers)
                && type != typeof(PostProcess) && type != typeof(Delirium) && type != typeof(Corpse)
                && type != typeof(LoadingScreen) && type != typeof(Particles) && type != typeof(Effects) && type != typeof(Mtx)) return null;
            string[]? required = patch switch
            {
                Camera => [".ot", ".otc"], Minimap => [".hlsl"], ColorMods => [".csd"],
                MonsterIcons => [".ot", ".datc64"], AtlasFog => [".fxgraph"], MonsterHP => [".ot"],
                Shadow or Light or EnvironmentLayers => [".env"], PostProcess => [".hlsl"],
                Delirium => [".ao", ".aoc"], Corpse => [".ot"], LoadingScreen => [".ui"],
                Particles or Effects or Mtx => ((FolderSweepPatch)patch).Extensions.ToArray(),
                _ => null
            };
            if (required is null) return null;
            extensions.UnionWith(required);
        }
        return extensions;
    }

    public static DirectoryNode Build(LibBundle3.Index index, IReadOnlySet<string>? extensions = null)
    {
        var root = new Directory("", null);
        foreach (var record in index.Files.Values.Where(f => !string.IsNullOrEmpty(f.Path) && (extensions is null || Matches(f.Path, extensions))).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            var path = record.Path.AsSpan();
            DirectoryNode parent = root;
            while (true)
            {
                var slash = path.IndexOf('/');
                if (slash < 0) break;
                var name = path[..slash];
                DirectoryNode child;
                if (parent.Children.Count > 0 && parent.Children[^1] is DirectoryNode previous && name.SequenceEqual(previous.Name)) child = previous;
                else { child = new Directory(name.ToString(), parent); parent.Children.Add(child); }
                parent = child;
                path = path[(slash + 1)..];
            }
            parent.Children.Add(new File(record, parent));
        }
        return root;
    }

    private static bool Matches(string path, IReadOnlySet<string> extensions)
    {
        var dot = path.LastIndexOf('.');
        if (dot < 0 || dot < path.LastIndexOf('/')) return false;
        return extensions.Contains(path[dot..]);
    }
}
