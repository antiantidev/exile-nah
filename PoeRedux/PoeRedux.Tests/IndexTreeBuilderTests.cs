using LibBundle3.Nodes;
using PoeRedux.Models;
using PoeRedux.Patches;
using PoeRedux.Services;
using Xunit;

namespace PoeRedux.Tests;

public class IndexTreeBuilderTests
{
    [Theory]
    [InlineData(PoeGame.PoE1)]
    [InlineData(PoeGame.PoE2)]
    public void FilteredTreeKeepsTheSamePatchPlan(PoeGame gameVersion)
    {
        var files = new Dictionary<string, byte[]>
        {
            ["metadata/characters/character.ot"] = SyntheticGame.Utf16("team = 1\r\n"),
            ["metadata/characters/npc.otc"] = SyntheticGame.Utf16("SetCustomCameraSpeed();"),
            ["metadata/monsters/monster.ot"] = SyntheticGame.Utf16("Life {}"),
            ["metadata/environmentsettings/test.env"] = SyntheticGame.Utf16("fog = true"),
            ["metadata/effects/environment/league_affliction/test.ao"] = SyntheticGame.Utf16("client {}"),
            ["metadata/particles/fire/test.pet"] = SyntheticGame.Utf16("particle"),
            ["metadata/effects/fire/test.epk"] = SyntheticGame.Utf16("effect"),
            ["metadata/ui/loadingstate/test.ui"] = SyntheticGame.Utf16("begin label"),
            ["metadata/materials/environment/worldmap/worldmap_fogofwar.fxgraph"] = SyntheticGame.Utf16("nodes: []"),
            ["shaders/minimap_visibility_pixel.hlsl"] = System.Text.Encoding.ASCII.GetBytes("res_color = float4(1.0f, 0.0f, 0.0f, 1.0f);"),
            ["shaders/minimap_blending_pixel.hlsl"] = System.Text.Encoding.ASCII.GetBytes("shader"),
            ["shaders/postprocessuber.hlsl"] = System.Text.Encoding.ASCII.GetBytes("shader"),
            ["data/statdescriptions/test.csd"] = SyntheticGame.Utf16("description"),
            ["metadata/statdescriptions/test.csd"] = SyntheticGame.Utf16("description"),
            ["art/unrelated/test.dds"] = [1, 2, 3],
        };
        using var game = new SyntheticGame(files);
        game.Use(index =>
        {
            var patches = PatchCatalog.Create(gameVersion).Where(p => p.Id != "black-screen").ToList();
            var fullTree = index.BuildTree(true);
            foreach (var selection in patches.Select(p => (IReadOnlyList<IPatch>)new[] { p }).Append(patches))
            {
                var extensions = IndexTreeBuilder.RequiredExtensions(selection);
                Assert.NotNull(extensions);
                var full = Collect(fullTree, selection);
                var filtered = Collect(IndexTreeBuilder.Build(index, extensions), selection);
                Assert.Equal(full, filtered);
            }
            return 0;
        });
    }

    [Fact]
    public void UnsupportedPatchUsesFullTree()
    {
        Assert.Null(IndexTreeBuilder.RequiredExtensions([new UnknownPatch()]));
    }

    private static string[] Collect(DirectoryNode root, IReadOnlyList<IPatch> patches)
    {
        var plan = new PatchPlan();
        for (var i = 0; i < patches.Count; i++) { plan.Patch = i; patches[i].Collect(root, plan); }
        return plan.Files.Select(f => f.Path + "|" + string.Join(",", f.Transforms.Select(t => t.Patch))).Order(StringComparer.Ordinal).ToArray();
    }

    private sealed class UnknownPatch : IPatch
    {
        public string Id => "unknown";
        public string Name => "unknown";
        public string Description => "unknown";
        public void Collect(DirectoryNode root, PatchPlan plan) { }
    }
}
