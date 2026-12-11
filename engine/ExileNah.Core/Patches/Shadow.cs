using LibBundle3.Nodes;
using ExileNah.Helpers;

namespace ExileNah.Patches;

public class Shadow : IPatch
{
    public string Id => "shadow";
    public string Name => "Shadows";
    public string Description => "No shadows";

    public void Collect(DirectoryNode root, PatchPlan plan) =>
        EnvironmentSettings.EditAll(root, plan, EnvironmentSettings.DisableShadows);
}
