using System.Security.Cryptography;
using System.Text.Json;

namespace IgdrasilEngine.Engine.Authentication;

public sealed record SignedLicense(byte[] Payload, byte[] Signature)
{
    public LicenseGrant Verify(string publicKey, LicenseRequest request, ulong steamId, bool cached, long now)
    {
        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        if (!verifier.VerifyData(Payload, Signature, HashAlgorithmName.SHA256))
            throw new CryptographicException("Invalid license signature.");
        var grant = JsonSerializer.Deserialize<LicenseGrant>(Payload) ?? throw new InvalidDataException();
        if (grant.AppId != request.AppId || grant.DepotId != request.DepotId || grant.SteamId != steamId ||
            grant.Release != request.Release || grant.Mode != request.Mode || grant.Device != request.Device ||
            (cached ? grant.Mode != ServerAuthenticationMode.OfflineActivation : grant.Nonce != request.Nonce) ||
            grant.Issued > now + 300 || grant.Expires <= now ||
            (grant.Mode == ServerAuthenticationMode.VerifyWhenOnline ? grant.Key != null : grant.Key?.Length != 32))
            throw new CryptographicException("License expired or issued for a different launch, account or device.");
        return grant;
    }
}
