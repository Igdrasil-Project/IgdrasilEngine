using IgdrasilEngine.RuneTooling.LanguageServer;

try
{
    if(args.Contains("--prepare-toolchain",StringComparer.Ordinal))
    {
        using var settings=System.Text.Json.JsonDocument.Parse(await Console.In.ReadToEndAsync());
        var options=RuneServerOptions.Read(settings.RootElement,new());
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var tools=await new RuneToolchain().PrepareAsync(options,new Progress<string>(Console.Error.WriteLine),timeout.Token);
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(tools,new System.Text.Json.JsonSerializerOptions {PropertyNamingPolicy=System.Text.Json.JsonNamingPolicy.CamelCase}));
        return 0;
    }
    var server=new RuneLanguageServer(new LspConnection(Console.OpenStandardInput(),Console.OpenStandardOutput()));
    return await server.RunAsync();
}
catch(Exception error) { Console.Error.WriteLine("Rune Language Server: "+error.Message); return 1; }
