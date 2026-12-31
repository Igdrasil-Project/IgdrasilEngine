using System.Text.Json;

namespace IgdrasilAuth.Server;

internal sealed class SteamVerifier(HttpClient http, string publisherKey)
{
    public async Task<ulong?> VerifyAsync(uint app, string ticket, string identity, CancellationToken cancellation)
    {
        using var auth = await Query("ISteamUserAuth/AuthenticateUserTicket/v1/", app,
            $"ticket={ticket}&identity={identity}", cancellation);
        var response = auth.RootElement.GetProperty("response");
        if (response.TryGetProperty("error", out var error))
        {
            if (error.GetProperty("errorcode").GetInt32() == 101) return null;
            throw new InvalidDataException("Steam authentication service error.");
        }
        var result = response.GetProperty("params");
        if (result.GetProperty("result").GetString() != "OK") return null;
        var id = ulong.Parse(result.GetProperty("steamid").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        using var ownership = await Query("ISteamUser/CheckAppOwnership/v4/", app, $"steamid={id}", cancellation);
        return ownership.RootElement.GetProperty("appownership").GetProperty("ownsapp").GetBoolean() ? id : null;
    }

    private async Task<JsonDocument> Query(string path, uint app, string query, CancellationToken cancellation)
    {
        // Keep the publisher credential out of URLs and avoid logging ticket-bearing request URIs.
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://partner.steam-api.com/{path}?appid={app}&{query}");
        request.Headers.Add("x-webapi-key", publisherKey);
        using var response = await http.SendAsync(request, cancellation);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellation));
    }
}
