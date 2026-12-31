using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace IgdrasilEngine.Engine.Authentication;

public sealed record LicenseRequest(uint AppId, uint DepotId, string Release, ServerAuthenticationMode Mode,
    string Ticket, string Nonce, string Device)
{
    /// <summary>Bind the Steam ticket to this launch and device without sending device identifiers to Steam.</summary>
    [JsonIgnore]
    public string Identity
    {
        get
        {
            var input = FormattableString.Invariant($"v1/{AppId}/{DepotId}/{Release}/{Mode}/{Nonce}/{Device}");
            return "igdrasil-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 16));
        }
    }

    public override string ToString() => $"LicenseRequest({AppId}, {DepotId}, {Mode})";
}
