using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace IgdrasilEngine.Engine.Authentication;

/// <summary>Public configuration baked into the bootstrap.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ServerAuthenticationOptions
{
    public ServerAuthenticationMode Mode { get; init; }
    public string Endpoint { get; init; } = "";
    public string Release { get; init; } = "";
    public string PublicKey { get; init; } = "";
    [JsonIgnore]
    public bool RequiresKey => Mode is ServerAuthenticationMode.OnlineRequired or ServerAuthenticationMode.OfflineActivation;

    public void Validate()
    {
        if (Mode == ServerAuthenticationMode.Disabled) return;
        if (!Enum.IsDefined(Mode) || Release is not { Length: > 0 and <= 64 } ||
            !Release.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw new InvalidOperationException("Invalid authentication mode or release identifier.");
        if (!Uri.TryCreate(Endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0)
            throw new InvalidOperationException("Server authentication requires an HTTPS endpoint.");
        using var verifier = ECDsa.Create();
        verifier.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
    }
}
