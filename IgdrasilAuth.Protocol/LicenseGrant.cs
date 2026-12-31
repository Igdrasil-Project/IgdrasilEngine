namespace IgdrasilEngine.Engine.Authentication;

public sealed record LicenseGrant(uint AppId, uint DepotId, string Release, ServerAuthenticationMode Mode,
    ulong SteamId, string Nonce, string Device, long Issued, long? Expires, byte[]? Key);
