using System.Diagnostics;
using System.Text.Json;
using ExileNah.Tests;
using ExileNah.Models;
using ExileNah.Patches;
using ExileNah.Services;
using LibBundle3.Nodes;

// A disposable synthetic install and backup. No installed game files are touched.
if (args.Length == 2 && args[0] == "--fingerprint")
{
    var clock = Stopwatch.StartNew();
    var fingerprint = ExileNah.Services.GamePathCache.Fingerprint(args[1]);
    Console.WriteLine($"Index fingerprint computed in {clock.Elapsed.TotalSeconds:F3}s ({fingerprint.Length * 4} bits).");
    return;
}
if (args.Length == 2 && args[0] == "--find-delirium")
{
    using var stream = new FileStream(args[1], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    using var ggpk = new LibBundledGGPK3.BundledGGPK(stream, false, false);
    ggpk.Index.ParsePaths();
    var found = ggpk.Index.Files.Values.Select(f => f.Path).Where(p => p is not null && p.StartsWith("metadata/", StringComparison.OrdinalIgnoreCase) &&
        (p.Contains("delirium", StringComparison.OrdinalIgnoreCase) || p.Contains("league_affliction", StringComparison.OrdinalIgnoreCase)) &&
        (p.Contains("fog", StringComparison.OrdinalIgnoreCase) || p.Contains("mist", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".fxgraph", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".ao", StringComparison.OrdinalIgnoreCase)))
        .Order(StringComparer.Ordinal).ToArray();
    Console.WriteLine($"Matching paths: {found.Length}");
    foreach (var path in found.Where(p => p!.Contains("fog", StringComparison.OrdinalIgnoreCase) && !p.Contains("/art/", StringComparison.OrdinalIgnoreCase) && !p.Contains("microtransactions", StringComparison.OrdinalIgnoreCase) && !p.Contains("hideout", StringComparison.OrdinalIgnoreCase)).Take(100)) Console.WriteLine(path);
    return;
}
if (args.Length == 2 && args[0] == "--inspect-delirium-patch")
{
    string[] paths = ["metadata/effects/environment/league_affliction/fogattachment.ao", "metadata/effects/environment/league_affliction/ashes.ao", "metadata/effects/environment/league_affliction/fogattachment_ao_pass0.mat", "metadata/effects/environment/league_affliction/afflictionscreenspacefog.fxgraph", "metadata/effects/weather_attachments/league_delirium/guidingfog.ao"];
    var source = GameIndex.ReadFiles(args[1], paths);
    if (source.Any(x => x.Value is null)) throw new FileNotFoundException("A sample game file was not found.");
    var sampleFiles = source.ToDictionary(x => x.Key, x => x.Value!);
    using var sample = new SyntheticGame(sampleFiles);
    var result = sample.Use(index => PatchRunner.Run(index, [new Delirium()], PoeGame.PoE2));
    var after = sample.ReadAll();
    foreach (var path in paths)
    {
        var changed = !sampleFiles[path].AsSpan().SequenceEqual(after[path]);
        var before = SyntheticGame.Text(sampleFiles[path]);
        var next = SyntheticGame.Text(after[path]);
        Console.WriteLine($"{path}: changed={changed}, before={sampleFiles[path].Length}, after={after[path].Length}, fog-material-reference-before={before.Contains("fogAttachment_ao_pass0.mat", StringComparison.OrdinalIgnoreCase)}, after={next.Contains("fogAttachment_ao_pass0.mat", StringComparison.OrdinalIgnoreCase)}");
        if (path.EndsWith("/guidingfog.ao", StringComparison.Ordinal) && (!changed || !next.Contains("wind_stream_01.ao", StringComparison.OrdinalIgnoreCase) || next.Contains("screenSpaceWeatherEffect.fmt", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException("Guiding fog sample did not preserve its wind attachment or remove its screen mesh.");
    }
    sample.Use(index => PatchRunner.Restore(index, PoeGame.PoE2), false);
    var sampleRestored = sample.ReadAll();
    if (sampleFiles.Any(x => !x.Value.AsSpan().SequenceEqual(sampleRestored[x.Key]))) throw new InvalidDataException("Sample restore mismatch.");
    Console.WriteLine($"Synthetic Apply/Restore succeeded. Checked={result.FilesChecked}, changed={result.FilesWritten}.");
    return;
}
if (args.Length == 2 && args[0] == "--compare-plan")
{
    using var stream = new FileStream(args[1], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    using var ggpk = new LibBundledGGPK3.BundledGGPK(stream, false, false);
    var index = ggpk.Index;
    var clock = Stopwatch.StartNew(); index.ParsePaths(); clock.Stop();
    Console.WriteLine($"ParsePaths: {clock.Elapsed.TotalSeconds:F3}s");
    var ids = new[] { "camera", "minimap", "color-mods", "monster-icons", "atlas-fog", "monster-hp", "shadow", "post-process", "delirium", "corpse", "environment", "loading-screen" };
    var baseline = Compare(false);
    GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, true, true);
    var improved = Compare(true);
    var missing = baseline.Except(improved).Take(10).ToArray();
    var extra = improved.Except(baseline).Take(10).ToArray();
    Console.WriteLine($"Same paths and ordered patch sequences: {missing.Length == 0 && extra.Length == 0}; files={baseline.Count}");
    if (missing.Length > 0 || extra.Length > 0) throw new InvalidDataException($"Plan differs: missing {string.Join(", ", missing)}; extra {string.Join(", ", extra)}");
    return;

    HashSet<string> Compare(bool fast)
    {
        var patches = PatchCatalog.Create(PoeGame.PoE2).Where(p => ids.Contains(p.Id)).ToList();
        var timer = Stopwatch.StartNew();
        DirectoryNode root = fast ? IndexTreeBuilder.Build(index, IndexTreeBuilder.RequiredExtensions(patches)) : index.BuildTree(true);
        var treeSeconds = timer.Elapsed.TotalSeconds;
        var plan = new PatchPlan();
        for (var i = 0; i < patches.Count; i++) { plan.Patch = i; patches[i].Collect(root, plan); }
        timer.Stop();
        Console.WriteLine($"{(fast ? "Candidate" : "Original")}: tree={treeSeconds:F3}s prepare={timer.Elapsed.TotalSeconds:F3}s files={plan.Files.Count}");
        return plan.Files.Select(f => f.Path + "|" + string.Join(",", f.Transforms.Select(t => t.Patch))).ToHashSet(StringComparer.Ordinal);
    }
}
var sidecar = Path.GetFullPath(args[0]);
var runs = args.Length > 1 ? int.Parse(args[1]) : 3;
var files = new Dictionary<string, byte[]>();
var particle = SyntheticGame.Utf16("version 1\r\nParticleEffect { value = 12345 }\r\n");
var effect = SyntheticGame.Utf16("client\r\n{\r\n ParticleEffects { test = 1 }\r\n}\r\n");
for (var i = 0; i < 12000; i++)
{
    files[$"metadata/effects/spells/bench{i / 40:D4}/particle{i:D5}.pet"] = particle;
    files[$"metadata/effects/spells/bench{i / 40:D4}/effect{i:D5}.ao"] = effect;
}
using var game = new SyntheticGame(files, 256 * 1024);
var cacheDir = Path.Combine(game.BackupDirectory, "cache");
if (args.Length > 2 && args[2] == "nocache")
{
    Directory.CreateDirectory(game.BackupDirectory);
    cacheDir = Path.Combine(game.BackupDirectory, "cache-disabled");
    File.WriteAllText(cacheDir, "cache disabled for benchmark");
}
Console.WriteLine(args.Length > 2 && args[2] == "nocache" ? "cache: disabled" : "cache: enabled");
var coldBrowse = Browse();
var warmBrowse = Browse();
Console.WriteLine($"browse: cold={coldBrowse:F3}s warm={warmBrowse:F3}s");
var results = new List<(double apply, double restore)>();
for (var i = 0; i < runs; i++)
{
    var apply = Run("apply");
    var restore = Run("restore");
    if (apply.count != files.Count || restore.count != files.Count)
        throw new Exception($"Unexpected file count: apply {apply.count}, restore {restore.count}, expected {files.Count}");
    results.Add((apply.seconds, restore.seconds));
    Console.WriteLine($"run {i + 1}: apply={apply.seconds:F3}s restore={restore.seconds:F3}s files={files.Count}");
}
Console.WriteLine($"median: apply={results.Select(x => x.apply).Order().ElementAt(runs / 2):F3}s restore={results.Select(x => x.restore).Order().ElementAt(runs / 2):F3}s");
var restored = game.ReadAll();
foreach (var (path, expected) in files)
    if (!restored.TryGetValue(path, out var actual) || !expected.AsSpan().SequenceEqual(actual))
        throw new InvalidDataException($"Restore did not reproduce original data: {path}");
Console.WriteLine("Verified every restored file against the original bytes.");

double Browse()
{
    var start = new ProcessStartInfo(sidecar) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
    start.Environment["EXILENAH_CACHE_DIR"] = cacheDir;
    using var process = Process.Start(start)!;
    var watch = Stopwatch.StartNew();
    process.StandardInput.Write(JsonSerializer.Serialize(new { action = "explorer-list", game = "PoE2", path = game.IndexPath, gameDataPath = "metadata/effects/spells" }));
    process.StandardInput.Close();
    var output = process.StandardOutput.ReadToEnd();
    var error = process.StandardError.ReadToEnd(); process.WaitForExit(); watch.Stop();
    using var result = JsonDocument.Parse(output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? throw new Exception(error));
    if (!result.RootElement.GetProperty("ok").GetBoolean()) throw new Exception(output);
    if (result.RootElement.GetProperty("data").GetProperty("entries").GetArrayLength() != 300) throw new Exception("Unexpected folder count");
    return watch.Elapsed.TotalSeconds;
}

(double seconds, int count) Run(string action)
{
    var start = new ProcessStartInfo(sidecar) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
    start.Environment["EXILENAH_BACKUP_DIR"] = game.BackupDirectory;
    start.Environment["EXILENAH_CACHE_DIR"] = cacheDir;
    using var process = Process.Start(start)!;
    var watch = Stopwatch.StartNew();
    process.StandardInput.Write(JsonSerializer.Serialize(new { action, game = "PoE2", path = game.IndexPath, patches = new[] { "particles", "effects" } }));
    process.StandardInput.Close();
    string? last = null;
    while (process.StandardOutput.ReadLine() is { } line) last = line;
    var error = process.StandardError.ReadToEnd();
    process.WaitForExit();
    watch.Stop();
    using var result = JsonDocument.Parse(last ?? throw new Exception(error));
    if (!result.RootElement.GetProperty("ok").GetBoolean()) throw new Exception(last);
    var data = result.RootElement.GetProperty("data");
    return (watch.Elapsed.TotalSeconds, data.GetProperty(action == "apply" ? "FilesWritten" : "FilesRestored").GetInt32());
}
