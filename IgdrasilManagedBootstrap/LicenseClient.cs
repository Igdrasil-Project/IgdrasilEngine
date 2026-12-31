using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IgdrasilEngine.Engine.Authentication;

namespace IgdrasilManagedBootstrap;

internal static class LicenseClient
{
    internal static byte[]? Authorize(ServerAuthenticationOptions options, uint app, uint depot, ulong id,
        Func<string, string?> ticket, HttpClient http, IActivationStore store)
    {
        if (options.Mode == ServerAuthenticationMode.Disabled) return null;
        options.Validate();
        var offline = options.Mode == ServerAuthenticationMode.OfflineActivation;
        var scope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"v1/{options.PublicKey}/{options.Endpoint}/{app}/{depot}/{id}/{options.Release}/{options.Mode}")));
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var request = new LicenseRequest(app, depot, options.Release, options.Mode, "", nonce,
            offline ? store.Device(scope) : scope);
        var token = ticket(request.Identity);
        var response = token == null ? null : Fetch(http, options.Endpoint, request with { Ticket = token });
        using (response)
        {
            if (response == null || response.StatusCode is HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway)
            {
                if (options.Mode == ServerAuthenticationMode.VerifyWhenOnline) return null;
                if (!offline || store.Read(scope) is not { } cache)
                    throw new InvalidOperationException("Online authorization required. Connect Steam and try again.");
                return Verify(cache, true);
            }
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
            {
                if (offline) store.Remove(scope);
                throw new UnauthorizedAccessException("Server denied this license.");
            }
            response.EnsureSuccessStatusCode();
            var data = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            var key = Verify(data, false);
            if (offline) store.Write(scope, data);
            return key;
        }

        byte[]? Verify(byte[] data, bool cached)
        {
            var signed = JsonSerializer.Deserialize<SignedLicense>(data, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                ?? throw new InvalidDataException("Missing license.");
            return signed.Verify(options.PublicKey, request, id, cached, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Key;
        }
    }

    private static HttpResponseMessage? Fetch(HttpClient http, string endpoint, LicenseRequest request)
    {
        try { return http.PostAsJsonAsync(endpoint, request).GetAwaiter().GetResult(); }
        catch (TaskCanceledException) { return null; }
        catch (HttpRequestException e) when (e.HttpRequestError is HttpRequestError.ConnectionError
            or HttpRequestError.NameResolutionError) { return null; }
    }
}
