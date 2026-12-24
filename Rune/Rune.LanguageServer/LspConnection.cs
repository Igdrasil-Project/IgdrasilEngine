using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace IgdrasilEngine.RuneTooling.LanguageServer;

/// <summary>UTF-8 Content-Length JSON-RPC framing. Stdout carries protocol bytes only.</summary>
public sealed class LspConnection(Stream input,Stream output)
{
    private readonly SemaphoreSlim _writer=new(1,1);
    private static readonly JsonSerializerOptions JsonOptions=new() {PropertyNamingPolicy=JsonNamingPolicy.CamelCase,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};
    public async Task<JsonElement?> ReadAsync(CancellationToken cancellationToken)
    {
        var header=new List<byte>(); var one=new byte[1];
        while(true)
        {
            if(await input.ReadAsync(one,cancellationToken).ConfigureAwait(false)==0) return header.Count==0 ? null : throw new EndOfStreamException("Truncated LSP header.");
            header.Add(one[0]);
            if(header.Count>8192) throw new InvalidDataException("LSP header too large.");
            if(header.Count>=4 && header[^4]==13 && header[^3]==10 && header[^2]==13 && header[^1]==10) break;
        }
        var lengthLine=Encoding.ASCII.GetString(header.ToArray()).Split("\r\n",StringSplitOptions.RemoveEmptyEntries).SingleOrDefault(line=>line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
        if(lengthLine is null || !int.TryParse(lengthLine[(lengthLine.IndexOf(':')+1)..].Trim(),out var length) || length<0 || length>16*1024*1024) throw new InvalidDataException("Invalid LSP Content-Length.");
        var body=new byte[length]; await input.ReadExactlyAsync(body,cancellationToken).ConfigureAwait(false);
        using var document=JsonDocument.Parse(body); return document.RootElement.Clone();
    }
    public async Task SendAsync(object value,CancellationToken cancellationToken=default)
    {
        var body=JsonSerializer.SerializeToUtf8Bytes(value,JsonOptions);
        var header=Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await _writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await output.WriteAsync(header,cancellationToken).ConfigureAwait(false); await output.WriteAsync(body,cancellationToken).ConfigureAwait(false); await output.FlushAsync(cancellationToken).ConfigureAwait(false); }
        finally { _writer.Release(); }
    }
}
