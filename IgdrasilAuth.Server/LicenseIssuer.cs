using System.Security.Cryptography;
using System.Text.Json;
using IgdrasilEngine.Engine.Authentication;

namespace IgdrasilAuth.Server;

/// <summary>Validates Steam tickets and signs authorizations for one configured release.</summary>
public sealed class LicenseIssuer
{
    private readonly uint _appId;
    private readonly uint _depot;
    private readonly string _release;
    private readonly ServerAuthenticationMode _mode;
    private readonly SteamVerifier _steam;
    private readonly ECDsa _signer;
    private readonly object _signingLock = new();
    private readonly byte[]? _key;
    private readonly TimeSpan? _lifetime;

    /// <summary>The caller owns the signing key and HTTP client. Disable redirects and URI logging.</summary>
    public LicenseIssuer(uint appId, uint depotId, string release, ServerAuthenticationMode mode,
        HttpClient http, string publisherKey, ECDsa signer, byte[]? contentSecret = null, TimeSpan? offlineLifetime = null)
    {
        if (appId == 0 || depotId == 0 || !Enum.IsDefined(mode) || mode == ServerAuthenticationMode.Disabled)
            throw new ArgumentException("Invalid Steam release configuration.");
        ArgumentException.ThrowIfNullOrWhiteSpace(release);
        ArgumentException.ThrowIfNullOrWhiteSpace(publisherKey);
        if (offlineLifetime <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(offlineLifetime));
        _appId = appId;
        _depot = depotId;
        _release = release;
        _mode = mode;
        _steam = new SteamVerifier(http, publisherKey);
        _signer = signer;
        _lifetime = mode == ServerAuthenticationMode.OfflineActivation ? offlineLifetime : TimeSpan.FromMinutes(2);
        if (mode != ServerAuthenticationMode.VerifyWhenOnline)
            _key = ReleaseContent.DeriveKey(contentSecret ?? throw new ArgumentNullException(nameof(contentSecret)),
                appId, depotId, release, mode);
    }

    /// <summary>Returns null on denial. Malformed requests and service failures throw separately.</summary>
    /// <param name="request">Untrusted request from the bootstrap.</param>
    /// <param name="allow">Optional policy for the SteamID returned by Valve.</param>
    /// <param name="cancellation">Caller cancellation.</param>
    public async Task<SignedLicense?> AuthorizeAsync(LicenseRequest request,
        Func<ulong, CancellationToken, Task<bool>>? allow = null, CancellationToken cancellation = default)
    {
        if (request.AppId != _appId || request.DepotId != _depot || request.Release != _release || request.Mode != _mode ||
            request.Ticket is not { Length: > 0 and <= 5120 } || request.Ticket.Length % 2 != 0 ||
            !request.Ticket.All(char.IsAsciiHexDigit) || request.Nonce is not { Length: 32 } ||
            !request.Nonce.All(char.IsAsciiHexDigit) || request.Device is not { Length: 64 } ||
            !request.Device.All(char.IsAsciiHexDigit)) throw new ArgumentException("Invalid authorization request.");

        var id = await _steam.VerifyAsync(_appId, request.Ticket, request.Identity, cancellation);
        if (!id.HasValue || (allow != null && !await allow(id.Value, cancellation))) return null;

        var now = DateTimeOffset.UtcNow;
        var grant = new LicenseGrant(_appId, _depot, _release, _mode, id.Value, request.Nonce, request.Device,
            now.ToUnixTimeSeconds(), _lifetime.HasValue ? now.Add(_lifetime.Value).ToUnixTimeSeconds() : null, _key);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(grant);
        lock (_signingLock)
            return new SignedLicense(bytes, _signer.SignData(bytes, HashAlgorithmName.SHA256));
    }
}
