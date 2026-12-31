# IgdrasilAuth.Server

Reference `IgdrasilAuth.Server.csproj` from your .NET 8 service. Its only project dependency is `IgdrasilAuth.Protocol`. Hosting, routing, storage and account policy belong to the caller. The optional [sample host](../IgdrasilAuthServer/Program.cs) maps one configured release to `POST /v1/authorize`.

## Handling a request

Use a long-lived HTTP client for Steam with redirects disabled, a bounded timeout and no logging of request URIs. Keep the signer and client alive for the lifetime of the issuer. Use one issuer per trusted release configuration. Never select keys or policy from unvalidated client input.

```csharp
using IgdrasilAuth.Server;
using IgdrasilEngine.Engine.Authentication;

var issuer = new LicenseIssuer(appId, depotId, "game-1.0",
    ServerAuthenticationMode.OfflineActivation, steamHttp, publisherKey,
    signingKey, contentSecret, TimeSpan.FromDays(30));

SignedLicense? response = await issuer.AuthorizeAsync(request,
    allow: (steamId, token) => accounts.CanPlayAsync(steamId, token),
    cancellation: cancellationToken);
```

The optional policy runs only after [Steam ticket verification](https://partner.steamgames.com/doc/webapi/ISteamUserAuth#AuthenticateUserTicket) and [ownership verification](https://partner.steamgames.com/doc/webapi/ISteamUser#CheckAppOwnership). Omit it for a license-only check. The HTTP client must reach `partner.steam-api.com`. Keep the publisher key on the server.

Deserialize the HTTPS body as `LicenseRequest` with web JSON defaults. Return the signed response unchanged as JSON with HTTP 200, or HTTP 403 for null. Use HTTP 400 for malformed requests and 503 for temporary upstream failures. Set Cache-Control to no-store, cap request sizes and rate-limit requests. Never log ticket URLs, response bodies, content keys or publisher credentials. Treat grants as confidential even though they are signed.

## Sample host

Use a private working directory outside the repository. Generate a P-256 signing key once with `openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out signer.pem` and restrict access to the service account. Set `IGDRASIL_SIGNING_KEY_FILE` to its absolute path. From the repository root, run `dotnet run --project IgdrasilAuthServer -- public-key` and copy only the public output into the [build manifest](../IgdrasilProjectBuilder/Docs/index.md).

Set these values via a secret manager or the service environment.

| Setting | Purpose |
|---|---|
| STEAM_PUBLISHER_KEY | Publisher credential for the configured game |
| IGDRASIL_APP_ID, IGDRASIL_DEPOT_ID | Matching decimal Steam identifiers |
| IGDRASIL_RELEASE, IGDRASIL_MODE | Matching release and enabled mode |
| IGDRASIL_CONTENT_SECRET | 32 random bytes, Base64, shared only with trusted build machines. Omit for VerifyWhenOnline |
| IGDRASIL_OFFLINE_DAYS | Optional positive lifetime for OfflineActivation. Omit for no expiry |
| IGDRASIL_SIGNING_KEY_FILE | Private ECDSA PEM path, server only |

Configure Kestrel HTTPS with a trusted certificate and run `dotnet run --project IgdrasilAuthServer --urls https://localhost:7443`. The sample rejects cleartext requests. Avoid using development certificates in production. Keep old release endpoints available while clients still use those builds. A new endpoint, public key, release, mode or Steam identity requires a new activation.

The sample does not implement an account database or persistent bans. Offline users cannot receive revocations until they reconnect. The server releases the same content key to authorized clients of a given release. Do not treat client-side storage as a guarantee against extraction.
