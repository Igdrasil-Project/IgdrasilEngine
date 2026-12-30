using System.Text.Json;
using IgdrasilEngine.RuneTooling.LanguageServer;

internal static class SlangIndex
{
    internal static async Task Run(string executable)
    {
        var directory = Directory.CreateTempSubdirectory("graphify-rune-");
        try
        {
            await using var client = new SlangProcessClient(executable, "");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var token = timeout.Token;
            await client.Initialize(directory.FullName, token);
            await client.Configure(token);
            int index = 0;
            while (await Console.In.ReadLineAsync() is { } line)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                using var input = JsonDocument.Parse(line);
                var uri = new Uri(Path.Combine(directory.FullName, $"{index++}.slang")).AbsoluteUri;
                var textDocument = new { uri };
                var text = input.RootElement.GetProperty("text").GetString();
                await File.WriteAllTextAsync(new Uri(uri).LocalPath, text, token);
                await client.Notify("textDocument/didOpen", new
                {
                    textDocument = new { uri, languageId = "slang", version = 1, text }
                }, token);
                var results = new List<object?>();
                foreach (var position in input.RootElement.GetProperty("positions").EnumerateArray())
                {
                    var reply = await client.Request("textDocument/definition", new { textDocument, position }, token);
                    if (reply.ValueKind == JsonValueKind.Array && reply.GetArrayLength() == 1)
                        reply = reply[0];
                    results.Add(reply.ValueKind == JsonValueKind.Object &&
                        reply.TryGetProperty("uri", out var target) &&
                        SlangSymbolIdentity.Normalize(target.GetString()!) == SlangSymbolIdentity.Normalize(uri)
                        ? reply.GetProperty("range").GetProperty("start") : null);
                }
                await client.Notify("textDocument/didClose", new { textDocument }, token);
                Console.WriteLine(JsonSerializer.Serialize(results));
            }
        }
        finally { directory.Delete(recursive: true); }
    }
}
