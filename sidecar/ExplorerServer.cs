using System.Text.Json;
using PoeRedux.Services;

// One JSON request and response per line; the session is private to this process.
internal static class ExplorerServer
{
    public static void Run()
    {
        Console.InputEncoding = new System.Text.UTF8Encoding(false);
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        GameExplorer.Session? session = null;
        try
        {
            while (Console.ReadLine() is { } line)
            {
                try
                {
                    var request = JsonSerializer.Deserialize<Request>(line, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? throw new InvalidDataException("Missing request.");
                    if (request.Action is not ("explorer-list" or "explorer-read")) throw new InvalidDataException("Unknown action.");
                    var path = request.Path?.Trim() ?? "";
                    if (!GameIndex.IsSupported(path) || !File.Exists(path)) throw new InvalidDataException("Choose an existing game file first.");
                    if (session is null || !session.IsCurrent(path))
                    {
                        session?.Dispose();
                        session = null;
                        session = new GameExplorer.Session(path);
                    }
                    var data = request.Action == "explorer-list" ? session.List(request.GameDataPath) : session.Read(request.GameDataPath);
                    Console.WriteLine(JsonSerializer.Serialize(new { ok = true, data }));
                }
                catch (Exception e) { Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = e.Message })); }
                Console.Out.Flush();
            }
        }
        finally { session?.Dispose(); }
    }
}
