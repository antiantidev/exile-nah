using System.Text;
using System.Buffers.Binary;
using BCnEncoder.Decoder;
using ExileNah.Data;
using ExileNah.Services;
using LibBundle3;
using LibBundledGGPK3;
using BundleIndex = LibBundle3.Index;

// Read-only views of the game index.
internal static class GameExplorer
{
    private static bool Diagnostics => Environment.GetEnvironmentVariable("EXILENAH_EXPLORER_DIAGNOSTICS") == "1";
    private static void Trace(string message) { if (Diagnostics) Console.Error.WriteLine(message); }
    private const int MaxPreview = 256 * 1024;
    private const int MaxDdsBytes = 32 * 1024 * 1024;

    private static T WithIndex<T>(string path, Func<BundleIndex, T> read)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (path.EndsWith(".ggpk", StringComparison.OrdinalIgnoreCase))
        {
            using var ggpk = new BundledGGPK(stream, false, false);
            return read(ggpk.Index);
        }
        using var index = new BundleIndex(stream, false, false, new DriveBundleFactory(Path.GetDirectoryName(Path.GetFullPath(path))!));
        return read(index);
    }

    private static string Normalize(string? path)
    {
        var value = (path ?? "").Replace('\\', '/').Trim('/');
        if (value.Split('/').Any(part => part is "." or "..") || value.Contains('\0'))
            throw new InvalidDataException("Invalid game data path.");
        return value;
    }

    public sealed class Session : IDisposable
    {
        private readonly FileStream _stream;
        private readonly BundledGGPK? _ggpk;
        private readonly BundleIndex _index;
        private bool _pathsParsed;
        private readonly Dictionary<string, object> _folders = new(StringComparer.OrdinalIgnoreCase);
        private GamePathCache? _cache;
        private bool _cacheChecked;
        private readonly long _length;
        private readonly DateTime _lastWrite;
        private readonly string? _indexFingerprint;
        public string Path { get; }

        public Session(string path)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Path = System.IO.Path.GetFullPath(path);
            var info = new FileInfo(Path);
            _length = info.Length;
            _lastWrite = info.LastWriteTimeUtc;
            string? before = null;
            try { before = GamePathCache.Fingerprint(Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
            Trace($"fingerprint before: {clock.ElapsedMilliseconds} ms, success={before is not null}");
            _stream = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            try
            {
                if (Path.EndsWith(".ggpk", StringComparison.OrdinalIgnoreCase))
                {
                    _ggpk = new BundledGGPK(_stream, false, false);
                    _index = _ggpk.Index;
                }
                else _index = new BundleIndex(_stream, false, false, new DriveBundleFactory(System.IO.Path.GetDirectoryName(Path)!));
                Trace($"open index: {clock.ElapsedMilliseconds} ms");
                if (before is not null)
                {
                    try { if (before == GamePathCache.Fingerprint(Path)) _indexFingerprint = before; }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
                }
                if (_indexFingerprint is null) _cacheChecked = true;
                Trace($"fingerprint after: {clock.ElapsedMilliseconds} ms, matched={_indexFingerprint is not null}");
            }
            catch { _stream.Dispose(); throw; }
        }

        public bool IsCurrent(string path)
        {
            if (!string.Equals(Path, System.IO.Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) return false;
            var info = new FileInfo(Path);
            return info.Exists && info.Length == _length && info.LastWriteTimeUtc == _lastWrite;
        }

        public object List(string? directory)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var folder = Normalize(directory);
            if (_folders.TryGetValue(folder, out var cached)) return cached;
            if (!_cacheChecked)
            {
                _cacheChecked = true;
                try
                {
                    _cache = GamePathCache.TryOpen(Path);
                    if (_cache is not null)
                    {
                        var fingerprint = _indexFingerprint!;
                        var current = _cache.IsCurrent(fingerprint);
                        Trace($"sqlite index: {(current ? "hit" : "miss")}, {clock.ElapsedMilliseconds} ms");
                        if (!current)
                        {
                            _cache.Reset(fingerprint);
                        }
                    }
                }
                catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
                { Trace($"sqlite unavailable: {e.GetType().Name}: {e.Message}"); _cache?.Dispose(); _cache = null; }
            }
            if (_cache is not null)
            {
                try
                {
                    var rows = _cache.Children(folder);
                    Trace($"sqlite folder: {(rows is null ? "miss" : "hit")}, {clock.ElapsedMilliseconds} ms");
                    if (rows is not null)
                    {
                        if (folder.Length > 0 && rows.Count == 0) throw new DirectoryNotFoundException("Game data folder not found.");
                        var entries = rows.Select(row => new { name = row.Name, kind = row.IsDirectory ? "folder" : "file", size = row.IsDirectory ? (long?)null : _index.TryGetFile(folder.Length == 0 ? row.Name : folder + "/" + row.Name, out var record) ? record.Size : throw new InvalidDataException("Cached game path no longer exists.") }).ToArray();
                        var cachedResult = new { path = folder, entries, truncated = false };
                        _folders[folder] = cachedResult;
                        return cachedResult;
                    }
                }
                catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or InvalidDataException)
                { Trace($"sqlite fallback: {e.GetType().Name}: {e.Message}"); _cache.Dispose(); _cache = null; }
            }
            if (!_pathsParsed)
            {
                _index.ParsePaths();
                _pathsParsed = true;
                Trace($"parse paths: {clock.ElapsedMilliseconds} ms");
            }
            var result = ListIndex(_index, folder, _cache, Path, _indexFingerprint);
            Trace($"list complete: {clock.ElapsedMilliseconds} ms");
            _folders[folder] = result;
            return result;
        }

        public object Read(string? path) => ReadIndex(_index, path);

        public void Dispose()
        {
            _cache?.Dispose();
            if (_ggpk is not null) _ggpk.Dispose();
            else _index.Dispose();
            _stream.Dispose();
        }
    }

    public static object List(string gamePath, string? directory)
    {
        using var session = new Session(gamePath);
        return session.List(directory);
    }

    private static object ListIndex(BundleIndex index, string folder, GamePathCache? cache, string gamePath, string? fingerprint)
    {
        var prefix = folder.Length == 0 ? "" : folder + "/";
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(string Name, long Size)>();
        foreach (var file in index.Files.Values)
        {
            var path = file.Path;
            if (path is null || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            var rest = path[prefix.Length..];
            if (rest.Length == 0) continue;
            var slash = rest.IndexOf('/');
            if (slash >= 0) folders.Add(rest[..slash]);
            else files.Add((rest, file.Size));
        }
        if (folder.Length > 0 && folders.Count == 0 && files.Count == 0)
            throw new DirectoryNotFoundException("Game data folder not found.");
        var entries = folders.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Select(name => new { name, kind = "folder", size = (long?)null })
            .Concat(files.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(file => new { name = file.Name, kind = "file", size = (long?)file.Size }));
        var result = entries.ToArray();
        if (cache is not null)
        {
            try
            {
                if (fingerprint == GamePathCache.Fingerprint(gamePath))
                    cache.StoreChildren(folder, result.Select(e => (e.name, e.kind == "folder")));
            }
            catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or InvalidDataException) { /* browsing still works without cache */ }
        }
        return new { path = folder, entries = result, truncated = false };
    }

    public static object Read(string gamePath, string? filePath) => WithIndex(gamePath, index => ReadIndex(index, filePath));

    private static object ReadIndex(BundleIndex index, string? filePath)
    {
        var path = Normalize(filePath);
        if (path.Length == 0 || !index.TryGetFile(path, out var record))
            throw new FileNotFoundException("Game data file not found.");
        var count = Math.Min(record.Size, MaxPreview);
        var bytes = record.Read(0..count).ToArray();
        string? text = null;
        string encoding = "binary";
        object? texture = null;
        string? previewNotice = null;
        object? table = null;
        if (path.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (record.Size > MaxDdsBytes) throw new InvalidDataException("DDS file exceeds the 32 MB preview limit.");
                var dds = record.Read().ToArray();
                if (dds.Length < 128 || !dds.AsSpan().StartsWith("DDS "u8)) throw new InvalidDataException("Invalid DDS header.");
                var height = BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12));
                var width = BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16));
                if (width <= 0 || height <= 0 || width > 2048 || height > 2048) throw new InvalidDataException("DDS dimensions exceed the 2048 × 2048 preview limit.");
                using var stream = new MemoryStream(dds, false);
                var pixels = new BcDecoder().Decode2D(stream);
                if (pixels.Width != width || pixels.Height != height) throw new InvalidDataException("DDS dimensions do not match decoded image.");
                var rgba = new byte[checked(width * height * 4)];
                var span = pixels.Span;
                for (var y = 0; y < height; y++) for (var x = 0; x < width; x++)
                {
                    var p = span[y, x]; var offset = (y * width + x) * 4;
                    rgba[offset] = p.r; rgba[offset + 1] = p.g; rgba[offset + 2] = p.b; rgba[offset + 3] = p.a;
                }
                texture = new { width, height, rgba = Convert.ToBase64String(rgba) };
                encoding = "DDS";
            }
            catch (Exception e) when (e is not OutOfMemoryException) { previewNotice = $"DDS preview unavailable: {e.Message}"; }
        }
        if (path.EndsWith(".datc64", StringComparison.OrdinalIgnoreCase) && record.Size <= MaxDdsBytes)
        {
            try
            {
                var dat = new Dat64(record.Read().ToArray());
                if (dat.RowCount < 0 || dat.RowWidth < 0) throw new InvalidDataException("Invalid row count.");
                var rowsPreview = Enumerable.Range(0, Math.Min(dat.RowCount, 20))
                    .Select(i => new { index = i, hex = Convert.ToHexString(dat.Row(i)[..Math.Min(dat.RowWidth, 64)]) }).ToArray();
                table = new { rows = dat.RowCount, rowWidth = dat.RowWidth, dataOffset = dat.DataOffset, rowsPreview };
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or OverflowException or DivideByZeroException) { previewNotice = "Table structure could not be verified."; }
        }
        string? imageType = record.Size <= MaxPreview && bytes.AsSpan().StartsWith(new byte[] { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a }) ? "image/png"
            : record.Size <= MaxPreview && bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xd8, 0xff }) ? "image/jpeg" : null;
        try
        {
            if (texture is not null) { }
            else if (imageType is not null) encoding = imageType;
            else if (bytes.AsSpan().StartsWith(new byte[] { 0xff, 0xfe }))
            {
                encoding = "UTF-16 LE";
                text = new UnicodeEncoding(false, true, true).GetString(bytes, 2, (bytes.Length - 2) & ~1);
            }
            else if (bytes.AsSpan().StartsWith(new byte[] { 0xfe, 0xff }))
            {
                encoding = "UTF-16 BE";
                text = new UnicodeEncoding(true, true, true).GetString(bytes, 2, (bytes.Length - 2) & ~1);
            }
            else if (LooksLikeUtf16(bytes))
            {
                encoding = "UTF-16 LE";
                text = new UnicodeEncoding(false, false, true).GetString(bytes, 0, bytes.Length & ~1);
            }
            else if (!bytes.AsSpan().Contains((byte)0))
            {
                encoding = "UTF-8";
                text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            }
        }
        catch (DecoderFallbackException) { text = null; encoding = "binary"; }
        if (text is not null && text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t' or '\f'))) { text = null; encoding = "binary"; }
        var hex = text is null && imageType is null && texture is null ? Convert.ToHexString(bytes.AsSpan(0, Math.Min(256, bytes.Length))) : null;
        var image = imageType is null ? null : $"data:{imageType};base64,{Convert.ToBase64String(bytes)}";
        return new { path, size = record.Size, encoding, text, hex, image, texture, table, previewNotice, truncated = texture is null && record.Size > count };
    }

    private static bool LooksLikeUtf16(byte[] bytes)
    {
        var pairs = Math.Min(bytes.Length / 2, 1024);
        if (pairs < 4) return false;
        var zeroHigh = 0; var zeroLow = 0;
        for (var i = 0; i < pairs; i++) { if (bytes[2 * i + 1] == 0) zeroHigh++; if (bytes[2 * i] == 0) zeroLow++; }
        return zeroHigh >= pairs * 3 / 5 && zeroLow < pairs / 10;
    }
}
