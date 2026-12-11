using LibBundle3.Nodes;
using ExileNah.Helpers;

namespace ExileNah.Patches;

public class Delirium : IPatch
{
    private const string GuidingFog = "metadata/effects/weather_attachments/league_delirium/guidingfog.ao";
    private static readonly HashSet<string> FogMesh = ["FixedMesh"];
    public string Id => "delirium";
    public string Name => "Delirium";
    public string Description => "No Delirium fog or ash";

    public void Collect(DirectoryNode root, PatchPlan plan)
    {
        var transform = Utf16.Edit(Edit);
        foreach (var file in GameTree.FindFiles(GameTree.FindDirectory(root, "metadata/effects/environment/league_affliction"), ".ao", ".aoc"))
            plan.Add(file, transform);

        // PoE 2 also has a screen-space Delirium weather attachment outside league_affliction.
        // Empty only the screen mesh; keep the attached wind object and the remaining components.
        if (GameTree.FindFile(root, GuidingFog) is { } guidingFog)
            plan.Add(guidingFog, Utf16.Edit(EditGuidingFog));
    }

    internal static string? EditGuidingFog(string text)
    {
        if (!text.Contains("screenSpaceWeatherEffect.fmt", StringComparison.OrdinalIgnoreCase)
            || !text.Contains("guiding_fog_ao_pass0.mat", StringComparison.OrdinalIgnoreCase)
            || System.Text.RegularExpressions.Regex.Matches(text, @"\bFixedMesh\s*\{").Count != 1) return null;
        var cleaned = AoFile.EmptyClientBlocks(text, FogMesh);
        return cleaned != text ? cleaned : null;
    }

    // The game's files end their lines with CR LF.
    private static string Lines(params string[] lines) => string.Join("\r\n", lines);

    private static readonly string EmptyFmtObject = Lines("version 3", "extends \"Metadata/FmtParent\"");

    private static readonly string FmtObjectWithRender = Lines(
        "version 3", "extends \"Metadata/FmtParent\"", "",
        "client", "{", "\tAnimatedRender", "\t{", "\t\tcannot_be_disabled = true", "\t}", "}");

    // A bare weather rig: the skeleton and bones stay, so whatever attaches to the object still finds them.
    private static readonly string WeatherRig = Lines(
        "version 3",
        "extends \"Metadata/Parent\"",
        "BaseAnimationEvents", "{", "}",
        "AnimationController", "{",
        "\tmetadata = \"Art/Models/Effects/enviro_effects/weather_attachments/generic_rig/weather_rig.amd\"",
        "}",
        "client", "{",
        "\tClientAnimationController", "\t{",
        "\t\tskeleton = \"Art/Models/Effects/enviro_effects/weather_attachments/generic_rig/weather_rig.ast\"",
        "\t}",
        "\tBoneGroups", "\t{",
        "\t\tbone_group = \"box false aux_box1 aux_box2 aux_box3 \"",
        "\t}",
        "}");

    // Swaps the delirium object for a stripped-down one with the same parent; null for a file that needs no change.
    internal static string? Edit(string data)
    {
        var replacement = data.Contains("Metadata/FmtParent", StringComparison.Ordinal)
            ? data.Contains("AnimatedRender", StringComparison.Ordinal) ? FmtObjectWithRender : EmptyFmtObject
            : data.Contains("Metadata/Parent", StringComparison.Ordinal) ? WeatherRig : null;
        // An earlier apply may have left the file as it would be now (a BOM in front is not part of the object).
        return replacement is null || data.TrimStart((char)0xFEFF) == replacement ? null : replacement;
    }
}
