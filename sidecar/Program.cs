using System.Text.Json;
using System.Text.Json.Nodes;
using ExileNah.Data;
using ExileNah.Models;
using ExileNah.Patches;
using ExileNah.Services;

if (args.Length == 1 && args[0] == "--explorer-server")
{
    ExplorerServer.Run();
    return;
}

// One JSON request on stdin, one response on stdout. Diagnostics stay on stderr.
try
{
    // Allows isolated integration tests to keep their backup files in a disposable directory.
    if (Environment.GetEnvironmentVariable("EXILENAH_BACKUP_DIR") is { Length: > 0 } backupDirectory)
        BackupStore.BackupDirectory = backupDirectory;
    var request = JsonSerializer.Deserialize<Request>(Console.In.ReadToEnd(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("Missing request.");
    var game = request.Game switch { "PoE1" => PoeGame.PoE1, "PoE2" => PoeGame.PoE2, _ => throw new InvalidDataException("Unknown game.") };
    var catalog = PatchCatalog.Create(game);
    object response;
    if (request.Action == "catalog")
    {
        var store = BackupStore.Open(game);
        try { response = new { patches = catalog.Select(Describe), backedUp = store.PatchedCount }; }
        finally { store.CloseArchives(); }
    }
    else if (request.Action is "explorer-list" or "explorer-read")
    {
        var path = request.Path?.Trim() ?? "";
        if (!GameIndex.IsSupported(path) || !File.Exists(path)) throw new InvalidDataException("Choose an existing game file first.");
        response = request.Action == "explorer-list" ? GameExplorer.List(path, request.GameDataPath) : GameExplorer.Read(path, request.GameDataPath);
    }
    else if (request.Action == "icons")
    {
        var path = request.Path?.Trim() ?? "";
        if (!GameIndex.IsSupported(path) || !File.Exists(path)) throw new InvalidDataException("Choose an existing game file first.");
        var (icons, problem) = MinimapIconPictures.Read(path, game);
        response = new { icons = icons.Select(i => new { i.Name, i.Rgba }), problem };
    }
    else
    {
        if (request.Action is not ("apply" or "restore")) throw new InvalidDataException("Unknown action.");
        var path = request.Path?.Trim() ?? "";
        if (!GameIndex.IsSupported(path) || !File.Exists(path)) throw new InvalidDataException("Choose an existing Content.ggpk or _.index.bin file.");
        var ids = request.Patches ?? [];
        if (request.Action == "apply" && (ids.Length == 0 || ids.Any(id => catalog.All(p => p.Id != id)))) throw new InvalidDataException("Select valid patches.");
        var patches = catalog.Where(p => ids.Contains(p.Id)).ToList();
        foreach (var patch in patches)
            if (patch is IPatchSettings settings && request.Settings?[patch.Id] is JsonObject options)
                settings.LoadSettings(options);
        using var log = RunLog.Start(request.Action, game.ToString());
        log.Line("file: " + path);
        log.Line("patches: " + string.Join(", ", ids));
        using var operationLock = new Mutex(false, "Local\\ExileNah-PoeRedux-Patch");
        bool locked;
        try { locked = operationLock.WaitOne(0); } catch (AbandonedMutexException) { locked = true; }
        if (!locked) throw new InvalidOperationException("Another Exile Nah operation is already running.");
        PatchResult result;
        try
        {
            var progress = new ConsoleProgress(log);
            try
            {
                // This sidecar is short-lived: the OS releases its memory on exit, so a full compacting GC only delays completion.
                result = GameIndex.Use(path, false, index =>
                {
                    // Mixed patch types need the full tree, but an existing cache can still be preserved
                    // across our writes because the patch engine does not add or rename game paths.
                    var cacheCanPlan = request.Action == "apply" && patches.All(p => p is FolderSweepPatch);
                    using var cache = GamePathCache.TryOpen(path);
                    var current = false;
                    if (cache is not null)
                    {
                        try
                        {
                            var fingerprint = GamePathCache.Fingerprint(path);
                            current = cache.IsCurrent(fingerprint);
                            log.Line(current ? "path cache: hit" : "path cache: miss");
                            if (!current && cacheCanPlan)
                            {
                                cache.Reset(fingerprint);
                                current = true;
                                log.Line("path cache: reset for this game index");
                            }
                        }
                        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
                        { log.Line("cache unavailable: " + e.Message); }
                    }
                    var patched = request.Action == "restore"
                        ? PatchRunner.Restore(index, game, progress)
                        : PatchRunner.Run(index, patches, game, progress, current ? cache : null);
                    // The patch engine only replaces existing file records; it never adds or renames game paths.
                    // Refresh the fingerprint while the game index is still locked, after a successful save.
                    if (current && cache is not null)
                    {
                        try { cache.UpdateFingerprint(GamePathCache.Fingerprint(path)); }
                        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
                        { log.Line("cache refresh deferred: " + e.Message); }
                    }
                    return patched;
                }, collectAfterUse: false);
            }
            finally { progress.Finish(); }
        }
        finally { operationLock.ReleaseMutex(); }
        log.Line($"checked {result.FilesChecked}, written {result.FilesWritten}, restored {result.FilesRestored}, backed up {result.FilesBackedUp}, replaced by game {result.FilesReplacedByGame}");
        response = new { result.FilesChecked, result.FilesWritten, result.FilesRestored, result.FilesBackedUp, result.FilesReplacedByGame, backedUp = result.PatchedCount, foundNothing = result.PatchesThatFoundNothing.Select(p => p.Name) };
    }
    Console.WriteLine(JsonSerializer.Serialize(new { ok = true, data = response }));
}
catch (Exception e)
{
    Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = e.Message }));
    Environment.ExitCode = 1;
}

static object Describe(IPatch patch)
{
    object? details = patch switch
    {
        Camera c => new { kind = "camera", zoom = c.ZoomLevel, min = Camera.MinZoom, max = Camera.MaxZoom },
        Minimap m => new { kind = "minimap", reveal = m.Reveal, walkableColor = m.WalkableColor.Hex, walkableOpacity = m.WalkableOpacity, edgeColor = m.EdgeColor.Hex, edgeOpacity = m.EdgeOpacity },
        ColorMods c => new { kind = "colors", groups = c.Groups.Select(g => new { id = g.Id, color = g.Color.Hex }), lines = c.Lines.Select(l => new { key = l.Key, text = l.Text, category = l.Category, enabled = c.Choices[l.Key].Enabled, group = c.Choices[l.Key].Group }) },
        MonsterIcons m => new { kind = "icons", switches = m.Switches.Select(s => new { id = s.Id, name = s.Name, on = !m.Off.Contains(s.Id), icon = m.IconOf(s.Id) }) },
        SwitchPatch s => new { kind = "switches", header = s.SwitchHeader, switches = s.Switches.Select(x => new { id = x.Id, name = x.Name, on = !s.Off.Contains(x.Id) }) },
        FolderSweepPatch f => new { kind = "folders", root = f.Root, kept = f.Kept },
        _ => null,
    };
    return new { id = patch.Id, name = patch.Name, description = patch.Description, details };
}

record Request(string Action, string Game, string? Path, string[]? Patches, JsonObject? Settings, string? GameDataPath);

sealed class ConsoleProgress(RunLog log) : IProgress<PatchProgress>
{
    private readonly object _lock = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private PatchStage? _stage;
    private long _stageStart;
    public void Report(PatchProgress value)
    {
        lock (_lock)
        {
            if (_stage != value.Stage)
            {
                if (_stage is { } previous) log.Line($"stage {previous}: {_clock.ElapsedMilliseconds - _stageStart} ms");
                else log.Line($"open index: {_clock.ElapsedMilliseconds} ms");
                _stage = value.Stage;
                _stageStart = _clock.ElapsedMilliseconds;
            }
            Console.WriteLine(JsonSerializer.Serialize(new { progress = new { stage = value.Stage.ToString(), done = value.Done, total = value.Total } }));
            Console.Out.Flush();
        }
    }

    public void Finish()
    {
        lock (_lock)
        {
            if (_stage is { } stage) log.Line($"stage {stage}: {_clock.ElapsedMilliseconds - _stageStart} ms");
            log.Line($"total engine time: {_clock.ElapsedMilliseconds} ms");
        }
    }
}
