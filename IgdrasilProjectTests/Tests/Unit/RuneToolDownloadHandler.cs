using System.Net;

namespace IgdrasilProjectTests.Tests.Unit;

internal sealed class RuneToolDownloadHandler(byte[] bytes) : HttpMessageHandler
{
    internal int Requests;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref Requests);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes), RequestMessage = request });
    }
}
