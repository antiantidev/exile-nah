using System.Diagnostics;
using System.Text.Json.Nodes;
using PoeRedux.Tests;
using Xunit;

public class SidecarTests
{
    private static JsonNode Call(SyntheticGame game, string request, List<JsonNode>? progress = null)
    {
        var exe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../src-tauri/binaries/sidecar/ExileNah.Sidecar.exe"));
        var start = new ProcessStartInfo(exe) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.Environment["EXILENAH_BACKUP_DIR"] = game.BackupDirectory;
        start.Environment["EXILENAH_CACHE_DIR"] = Path.Combine(game.BackupDirectory, "cache");
        using var process = Process.Start(start)!;
        process.StandardInput.Write(request);
        process.StandardInput.Close();
        var response = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(30000), "Sidecar did not finish");
        var messages = response.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => JsonNode.Parse(line)!).ToList();
        progress?.AddRange(messages.Where(message => message["progress"] is not null));
        return messages.LastOrDefault() ?? throw new Exception(error);
    }

    [Fact]
    public void ApplyUsesCameraSettingAndRestoreReturnsOriginal()
    {
        const string path = "metadata/characters/character.ot";
        const string original = "team = 1\r\n";
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [path] = SyntheticGame.Utf16(original) });
        var request = new JsonObject { ["action"] = "apply", ["game"] = "PoE1", ["path"] = game.IndexPath, ["patches"] = new JsonArray("camera"), ["settings"] = new JsonObject { ["camera"] = new JsonObject { ["zoom"] = 1.6 } } };
        var applied = Call(game, request.ToJsonString());
        Assert.True((bool)applied["ok"]!, applied.ToJsonString());
        Assert.Equal(1, (int)applied["data"]!["backedUp"]!);
        Assert.Contains("1.6", SyntheticGame.Text(game.ReadAll()[path]));
        var restored = Call(game, new JsonObject { ["action"] = "restore", ["game"] = "PoE1", ["path"] = game.IndexPath }.ToJsonString());
        Assert.True((bool)restored["ok"]!, restored.ToJsonString());
        Assert.Equal(0, (int)restored["data"]!["backedUp"]!);
        Assert.Equal(original, SyntheticGame.Text(game.ReadAll()[path]));
    }

    [Fact]
    public void CatalogDescribesGameSpecificOptions()
    {
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { ["a.txt"] = [1] });
        var result = Call(game, "{\"action\":\"catalog\",\"game\":\"PoE2\"}");
        Assert.True((bool)result["ok"]!);
        var patches = result["data"]!["patches"]!.AsArray();
        Assert.Contains(patches, p => (string?)p!["id"] == "atlas-fog");
        Assert.Contains(patches, p => (string?)p!["id"] == "camera" && (string?)p["details"]!["kind"] == "camera");
        Assert.Contains(patches, p => (string?)p!["id"] == "color-mods" && p["details"]!["lines"]!.AsArray().Count > 0);
    }

    [Fact]
    public void RestoreDoesNotOverwriteFilesReplacedByGameUpdate()
    {
        const string path = "metadata/characters/character.ot";
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [path] = SyntheticGame.Utf16("team = 1\r\n") });
        var applied = Call(game, new JsonObject { ["action"] = "apply", ["game"] = "PoE1", ["path"] = game.IndexPath, ["patches"] = new JsonArray("camera") }.ToJsonString());
        Assert.True((bool)applied["ok"]!, applied.ToJsonString());
        var updated = SyntheticGame.Utf16("team = 1\r\nnew game version\r\n");
        game.Update(new Dictionary<string, byte[]> { [path] = updated });
        var restored = Call(game, new JsonObject { ["action"] = "restore", ["game"] = "PoE1", ["path"] = game.IndexPath }.ToJsonString());
        Assert.True((bool)restored["ok"]!, restored.ToJsonString());
        Assert.Equal(updated, game.ReadAll()[path]);
        Assert.Equal(1, (int)restored["data"]!["FilesReplacedByGame"]!);
    }

    [Fact]
    public void MinimapRevealSettingReachesPatchEngine()
    {
        const string path = "shaders/minimap_visibility_pixel.hlsl";
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [path] = System.Text.Encoding.ASCII.GetBytes("res_color = float4(1.0f, 0.0f, 0.0f, 1.0f);\r\n") });
        var request = new JsonObject { ["action"] = "apply", ["game"] = "PoE1", ["path"] = game.IndexPath, ["patches"] = new JsonArray("minimap"), ["settings"] = new JsonObject { ["minimap"] = new JsonObject { ["reveal"] = 0.42 } } };
        var result = Call(game, request.ToJsonString());
        Assert.True((bool)result["ok"]!, result.ToJsonString());
        Assert.Contains("0.42f", System.Text.Encoding.ASCII.GetString(game.ReadAll()[path]));
    }

    [Fact]
    public void ExplorerListsAndPreviewsWithoutChangingGameFiles()
    {
        var files = new Dictionary<string, byte[]> { ["metadata/objects/test.ao"] = SyntheticGame.Utf16("client { ParticleEffects {} }"), ["metadata/data.bin"] = [0, 1, 2, 3], ["metadata/sample.png"] = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=") };
        using var game = new SyntheticGame(files);
        var folder = Call(game, new JsonObject { ["action"] = "explorer-list", ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = "metadata" }.ToJsonString());
        Assert.True((bool)folder["ok"]!, folder.ToJsonString());
        Assert.Contains(folder["data"]!["entries"]!.AsArray(), e => (string?)e!["name"] == "objects" && (string?)e["kind"] == "folder");
        var read = Call(game, new JsonObject { ["action"] = "explorer-read", ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = "metadata/objects/test.ao" }.ToJsonString());
        Assert.True((bool)read["ok"]!, read.ToJsonString());
        Assert.Contains("ParticleEffects", (string)read["data"]!["text"]!);
        var binary = Call(game, new JsonObject { ["action"] = "explorer-read", ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = "metadata/data.bin" }.ToJsonString());
        Assert.Equal("binary", (string)binary["data"]!["encoding"]!);
        var image = Call(game, new JsonObject { ["action"] = "explorer-read", ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = "metadata/sample.png" }.ToJsonString());
        Assert.StartsWith("data:image/png;base64,", (string)image["data"]!["image"]!);
        foreach (var (path, bytes) in files) Assert.Equal(bytes, game.ReadAll()[path]);
    }

    [Fact]
    public void ExplorerHandlesLargeFoldersDdsAndMetadata()
    {
        var files = Enumerable.Range(0, 4101).ToDictionary(i => $"metadata/many/file{i:D4}.ao", _ => new byte[] { 65 });
        files["metadata/plain.ot"] = System.Text.Encoding.Unicode.GetBytes("Stats { life = 10 }");
        var dds = new byte[136];
        "DDS "u8.CopyTo(dds); BitConverter.GetBytes(124).CopyTo(dds, 4); BitConverter.GetBytes(0x81007).CopyTo(dds, 8);
        BitConverter.GetBytes(4).CopyTo(dds, 12); BitConverter.GetBytes(4).CopyTo(dds, 16); BitConverter.GetBytes(8).CopyTo(dds, 20);
        BitConverter.GetBytes(32).CopyTo(dds, 76); BitConverter.GetBytes(4).CopyTo(dds, 80); "DXT1"u8.CopyTo(dds.AsSpan(84));
        BitConverter.GetBytes(0x1000).CopyTo(dds, 108); dds[128] = 0; dds[129] = 0xf8;
        files["metadata/test.dds"] = dds;
        var dat = new byte[20]; BitConverter.GetBytes(1).CopyTo(dat, 0); Array.Fill(dat, (byte)0xbb, 12, 8);
        files["metadata/test.datc64"] = dat;
        using var game = new SyntheticGame(files);
        JsonNode Read(string action, string path) => Call(game, new JsonObject { ["action"] = action, ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = path }.ToJsonString());
        var folder = Read("explorer-list", "metadata/many");
        Assert.True((bool)folder["ok"]!, folder.ToJsonString());
        Assert.Equal(4101, folder["data"]!["entries"]!.AsArray().Count);
        var text = Read("explorer-read", "metadata/plain.ot");
        Assert.Equal("Stats { life = 10 }", (string)text["data"]!["text"]!);
        var image = Read("explorer-read", "metadata/test.dds");
        Assert.True((bool)image["ok"]!, image.ToJsonString());
        Assert.Equal(4, (int)image["data"]!["texture"]!["width"]!);
        var rgba = Convert.FromBase64String((string)image["data"]!["texture"]!["rgba"]!);
        Assert.True(rgba[0] > 240 && rgba[1] < 10 && rgba[2] < 10);
        var table = Read("explorer-read", "metadata/test.datc64");
        Assert.Equal(1, (int)table["data"]!["table"]!["rows"]!);
        Assert.Equal(8, (int)table["data"]!["table"]!["rowWidth"]!);
    }

    [Fact]
    public void PathCacheDetectsGameIndexReplacementAndRecoversFromMissingRows()
    {
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { ["metadata/old/one.pet"] = SyntheticGame.Utf16("old") });
        JsonNode List() => Call(game, new JsonObject { ["action"] = "explorer-list", ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = "metadata" }.ToJsonString());
        var first = List();
        Assert.Contains(first["data"]!["entries"]!.AsArray(), e => (string?)e!["name"] == "old");
        var dbPath = Directory.GetFiles(Path.Combine(game.BackupDirectory, "cache"), "*.sqlite").Single();
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath};Pooling=False"))
        {
            db.Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "DELETE FROM folder_entries WHERE name='old'"; cmd.ExecuteNonQuery();
        }
        var repaired = List();
        Assert.Contains(repaired["data"]!["entries"]!.AsArray(), e => (string?)e!["name"] == "old");
        using var updated = new SyntheticGame(new Dictionary<string, byte[]> { ["metadata/new/two.pet"] = SyntheticGame.Utf16("new") });
        File.Copy(updated.IndexPath, game.IndexPath, true);
        var from = Path.Combine(Path.GetDirectoryName(updated.IndexPath)!, "Folders", "test", "bundle0.bundle.bin");
        var to = Path.Combine(Path.GetDirectoryName(game.IndexPath)!, "Folders", "test", "bundle0.bundle.bin");
        File.Copy(from, to, true);
        var next = List();
        Assert.Contains(next["data"]!["entries"]!.AsArray(), e => (string?)e!["name"] == "new");
        Assert.DoesNotContain(next["data"]!["entries"]!.AsArray(), e => (string?)e!["name"] == "old");
    }

    [Fact]
    public void WarmPathCacheAppliesAndRestoresFolderPatches()
    {
        const string file = "metadata/particles/fire/test.pet";
        var original = SyntheticGame.Utf16("particle");
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [file] = original });
        var list = Call(game, new JsonObject { ["action"] = "explorer-list", ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = "metadata/particles" }.ToJsonString());
        Assert.True((bool)list["ok"]!, list.ToJsonString());
        var request = new JsonObject { ["action"] = "apply", ["game"] = "PoE1", ["path"] = game.IndexPath, ["patches"] = new JsonArray("particles") };
        var apply = Call(game, request.ToJsonString());
        Assert.True((bool)apply["ok"]!, apply.ToJsonString());
        Assert.Equal(1, (int)apply["data"]!["FilesWritten"]!);
        var cacheFile = Directory.GetFiles(Path.Combine(game.BackupDirectory, "cache"), "*.sqlite").Single();
        string CachedFingerprint()
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={cacheFile};Pooling=False"); db.Open();
            using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT value FROM meta WHERE key='fingerprint-v2'";
            return (string)cmd.ExecuteScalar()!;
        }
        Assert.Equal(PoeRedux.Services.GamePathCache.Fingerprint(game.IndexPath), CachedFingerprint());
        var again = Call(game, request.ToJsonString());
        Assert.True((bool)again["ok"]!, again.ToJsonString());
        Assert.Equal(0, (int)again["data"]!["FilesWritten"]!);
        var restore = Call(game, new JsonObject { ["action"] = "restore", ["game"] = "PoE1", ["path"] = game.IndexPath }.ToJsonString());
        Assert.True((bool)restore["ok"]!, restore.ToJsonString());
        Assert.Equal(original, game.ReadAll()[file]);
        Assert.Equal(PoeRedux.Services.GamePathCache.Fingerprint(game.IndexPath), CachedFingerprint());
    }

    [Fact]
    public void MixedApplyPreservesValidDirectoryCache()
    {
        const string particle = "metadata/particles/fire/test.pet";
        const string character = "metadata/characters/character.ot";
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [particle] = SyntheticGame.Utf16("particle"), [character] = SyntheticGame.Utf16("team = 1\r\n") });
        var list = Call(game, new JsonObject { ["action"] = "explorer-list", ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = "metadata/particles" }.ToJsonString());
        Assert.True((bool)list["ok"]!, list.ToJsonString());
        var cacheFile = Directory.GetFiles(Path.Combine(game.BackupDirectory, "cache"), "*.sqlite").Single();
        var apply = Call(game, new JsonObject { ["action"] = "apply", ["game"] = "PoE1", ["path"] = game.IndexPath, ["patches"] = new JsonArray("camera", "particles") }.ToJsonString());
        Assert.True((bool)apply["ok"]!, apply.ToJsonString());
        Assert.Equal(2, (int)apply["data"]!["FilesWritten"]!);
        using var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={cacheFile};Pooling=False"); db.Open();
        using var fingerprint = db.CreateCommand(); fingerprint.CommandText = "SELECT value FROM meta WHERE key='fingerprint-v2'";
        Assert.Equal(PoeRedux.Services.GamePathCache.Fingerprint(game.IndexPath), (string)fingerprint.ExecuteScalar()!);
        using var folder = db.CreateCommand(); folder.CommandText = "SELECT count FROM folders WHERE folder='metadata/particles'";
        Assert.Equal(1L, (long)folder.ExecuteScalar()!);
    }

    [Fact]
    public void BrokenCacheDoesNotPreventApplyingChanges()
    {
        const string file = "metadata/particles/fire/test.pet";
        var original = SyntheticGame.Utf16("particle");
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [file] = original });
        var cacheDir = Path.Combine(game.BackupDirectory, "cache"); Directory.CreateDirectory(cacheDir);
        var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(game.IndexPath).ToUpperInvariant())));
        File.WriteAllText(Path.Combine(cacheDir, id + ".sqlite"), "not a database");
        var apply = Call(game, new JsonObject { ["action"] = "apply", ["game"] = "PoE1", ["path"] = game.IndexPath, ["patches"] = new JsonArray("particles") }.ToJsonString());
        Assert.True((bool)apply["ok"]!, apply.ToJsonString());
        Assert.Equal(1, (int)apply["data"]!["FilesWritten"]!);
        var restore = Call(game, new JsonObject { ["action"] = "restore", ["game"] = "PoE1", ["path"] = game.IndexPath }.ToJsonString());
        Assert.True((bool)restore["ok"]!, restore.ToJsonString());
        Assert.Equal(original, game.ReadAll()[file]);
    }

    [Fact]
    public void ExplorerSessionReusesIndexAndReloadsAfterAnUpdate()
    {
        const string path = "metadata/objects/test.ao";
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [path] = SyntheticGame.Utf16("original") });
        var exe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../src-tauri/binaries/sidecar/ExileNah.Sidecar.exe"));
        var start = new ProcessStartInfo(exe, "--explorer-server") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.Environment["EXILENAH_CACHE_DIR"] = Path.Combine(game.BackupDirectory, "cache");
        using var server = Process.Start(start)!;
        try
        {
            JsonNode Send(string action, string dataPath)
            {
                server.StandardInput.WriteLine(new JsonObject { ["action"] = action, ["game"] = "PoE1", ["path"] = game.IndexPath, ["gameDataPath"] = dataPath }.ToJsonString());
                server.StandardInput.Flush();
                return JsonNode.Parse(server.StandardOutput.ReadLine()!)!;
            }
            Assert.True((bool)Send("explorer-list", "metadata")["ok"]!);
            Assert.Equal("original", (string)Send("explorer-read", path)["data"]!["text"]!);
            game.Update(new Dictionary<string, byte[]> { [path] = SyntheticGame.Utf16("updated") });
            var updated = Send("explorer-read", path);
            Assert.True((bool)updated["ok"]!, updated.ToJsonString());
            Assert.Equal("updated", (string)updated["data"]!["text"]!);
        }
        finally { server.StandardInput.Close(); Assert.True(server.WaitForExit(30000)); }
    }

    [Fact]
    public void ApplyAndRestoreReportProgressStages()
    {
        const string path = "metadata/characters/character.ot";
        using var game = new SyntheticGame(new Dictionary<string, byte[]> { [path] = SyntheticGame.Utf16("team = 1\r\n") });
        var applyProgress = new List<JsonNode>();
        var apply = Call(game, new JsonObject { ["action"] = "apply", ["game"] = "PoE1", ["path"] = game.IndexPath, ["patches"] = new JsonArray("camera") }.ToJsonString(), applyProgress);
        Assert.True((bool)apply["ok"]!, apply.ToJsonString());
        Assert.Contains(applyProgress, message => (string?)message["progress"]!["stage"] == "Patching" && (int)message["progress"]!["done"]! == 1);
        Assert.Contains(applyProgress, message => (string?)message["progress"]!["stage"] == "Saving");
        var restoreProgress = new List<JsonNode>();
        var restore = Call(game, new JsonObject { ["action"] = "restore", ["game"] = "PoE1", ["path"] = game.IndexPath }.ToJsonString(), restoreProgress);
        Assert.True((bool)restore["ok"]!, restore.ToJsonString());
        Assert.Contains(restoreProgress, message => (string?)message["progress"]!["stage"] == "Writing" && (int)message["progress"]!["done"]! == 1);
    }
}
