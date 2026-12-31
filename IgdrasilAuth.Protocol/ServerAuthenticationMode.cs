using System.Text.Json.Serialization;

namespace IgdrasilEngine.Engine.Authentication;

[JsonConverter(typeof(JsonStringEnumConverter<ServerAuthenticationMode>))]
public enum ServerAuthenticationMode
{
    Disabled,
    VerifyWhenOnline,
    OnlineRequired,
    OfflineActivation
}
