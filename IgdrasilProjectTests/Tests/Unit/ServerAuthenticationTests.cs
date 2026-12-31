using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using IgdrasilAuth.Server;
using IgdrasilEngine.Editor.Build;
using IgdrasilEngine.Engine.Authentication;
using IgdrasilEngine.Engine.IO.AssetBundle;
using IgdrasilEngine.Engine.IO.AssetBundle.Serializers;
using IgdrasilEngine.Engine.Utils;
using IgdrasilManagedBootstrap;
using Mode = IgdrasilEngine.Engine.Authentication.ServerAuthenticationMode;

namespace IgdrasilProjectTests.Tests.Unit;

[TestFixture]
public class ServerAuthenticationTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request);
    }

    private sealed class Store : IActivationStore
    {
        public byte[]? Saved;
        public string Device(string scope) => scope;
        public byte[]? Read(string scope) => Saved;
        public void Write(string scope, byte[] data) => Saved = data;
        public void Remove(string scope) => Saved = null;
    }

    [TestCase(Mode.VerifyWhenOnline)]
    [TestCase(Mode.OnlineRequired)]
    [TestCase(Mode.OfflineActivation)]
    public void ModesEnforceOwnershipAndOfflinePolicy(Mode mode)
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var options = new ServerAuthenticationOptions
        {
            Endpoint = "https://example.invalid/v1/authorize", Release = "test", Mode = mode,
            PublicKey = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo())
        };
        var store = new Store();
        var owns = true;
        var available = true;
        var master = RandomNumberGenerator.GetBytes(32);
        using var valve = new HttpClient(new Handler(message =>
        {
            Assert.That(message.Headers.GetValues("x-webapi-key").Single(), Is.EqualTo("fixture"));
            var uri = message.RequestUri!;
            Assert.That(uri.Query, Does.Contain("appid=480"));
            if (uri.AbsolutePath.Contains("AuthenticateUserTicket"))
            {
                Assert.That(uri.Query, Does.Contain("ticket=1234&identity=igdrasil-"));
                return Task.FromResult(Json(new { response = new { @params = new { result = "OK", steamid = "99" } } }));
            }
            Assert.That(uri.Query, Does.Contain("steamid=99"));
            return Task.FromResult(Json(new { appownership = new { ownsapp = owns } }));
        }));
        var server = new LicenseIssuer(480, 481, "test", mode, valve, "fixture", signer, master);
        using var http = new HttpClient(new Handler(async message =>
        {
            if (!available) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            var request = await message.Content!.ReadFromJsonAsync<LicenseRequest>();
            var response = await server.AuthorizeAsync(request!);
            return response == null ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Json(response);
        }));
        byte[]? Launch(bool online) => LicenseClient.Authorize(options, 480, 481, 99,
            _ => online ? "1234" : null, http, store);

        if (mode == Mode.VerifyWhenOnline) Assert.That(Launch(false), Is.Null);
        else Assert.Throws<InvalidOperationException>(new Action(() => Launch(false)));
        var key = Launch(true);
        if (options.RequiresKey)
            Assert.That(key, Is.EqualTo(ReleaseContent.DeriveKey(master, 480, 481, "test", mode)));
        else Assert.That(key, Is.Null);
        Assert.That(store.Saved != null, Is.EqualTo(mode == Mode.OfflineActivation));
        available = false;
        if (mode == Mode.OnlineRequired) Assert.Throws<InvalidOperationException>(new Action(() => Launch(true)));
        else Assert.That(Launch(true), Is.EqualTo(key));
        if (mode == Mode.OfflineActivation) Assert.That(Launch(false), Is.EqualTo(key));
        available = true;
        owns = false;
        Assert.Throws<UnauthorizedAccessException>(new Action(() => Launch(true)));
        Assert.That(store.Saved, Is.Null);
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

    [Test]
    public void DisabledNeverRequestsTicket()
    {
        using var http = new HttpClient();
        Assert.That(LicenseClient.Authorize(new(), 0, 0, 0, _ => throw new AssertionException("Ticket requested"),
            http, new Store()), Is.Null);
    }

    [Test]
    public void ActivationRejectsTamperingWrongAccountExpiredOrReplayedResponse()
    {
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pub = Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        var request = new LicenseRequest(480, 481, "r1", Mode.OfflineActivation, "", "fresh", "device");
        var grant = new LicenseGrant(480, 481, "r1", request.Mode, 99, "old", "device", 1, 100, new byte[32]);
        var payload = JsonSerializer.SerializeToUtf8Bytes(grant);
        var signed = new SignedLicense(payload, signer.SignData(payload, HashAlgorithmName.SHA256));
        Assert.That(signed.Verify(pub, request, 99, true, 50).SteamId, Is.EqualTo(99));
        Assert.Throws<CryptographicException>(new Action(() => signed.Verify(pub, request, 99, false, 50)));
        Assert.Throws<CryptographicException>(new Action(() => signed.Verify(pub, request, 98, true, 50)));
        Assert.Throws<CryptographicException>(new Action(() => signed.Verify(pub, request, 99, true, 100)));
        Assert.Throws<CryptographicException>(new Action(() => signed.Verify(pub, request with { Device = "other" }, 99, true, 50)));
        payload[0] ^= 1;
        Assert.Throws<CryptographicException>(new Action(() => signed.Verify(pub, request, 99, true, 50)));
    }

    [Test]
    public void ServerLayerUnlocksAssemblyAndAssetBundles()
    {
        var file = Path.GetTempFileName();
        try
        {
            var key = RandomNumberGenerator.GetBytes(32);
            var local = AssemblyBundleWriter.CreateBundleKey("fixture", 480, 481);
            new AssemblyBundleWriter().Write(file, [], true, "fixture", 480, 481, releaseKey: key);
            var outer = EncryptionHelper.AesDecrypt(File.ReadAllBytes(file), local, EncryptionHelper.AesCreateIV("fixture"));
            var payload = ReleaseContent.Open(key, new MemoryStream(outer), false);
            var assetKey = HMACSHA256.HashData(key, local);
            Assert.That(payload[..32], Is.EqualTo(assetKey));
            var serializer = new AssetBundleBinarySerializer { EncryptionKey = assetKey };
            var data = serializer.Serialize(new AssetBundle());
            Assert.That(serializer.Deserialize(data), Is.Not.Null);
            data[^1] ^= 1;
            Assert.Throws<AuthenticationTagMismatchException>(new Action(() => serializer.Deserialize(data)));
            outer[21] ^= 1;
            Assert.Throws<AuthenticationTagMismatchException>(new Action(() => ReleaseContent.Open(key, new MemoryStream(outer), false)));
        }
        finally { File.Delete(file); }
    }

    [TestCase("yaml", "serverAuthentication:\n  mode: OfflineActivation\n  release: alpha")]
    [TestCase("json", """{"serverAuthentication":{"mode":"OfflineActivation","release":"alpha"}}""")]
    public void ManifestLoadsMode(string extension, string text)
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.{extension}");
        try
        {
            File.WriteAllText(path, text);
            var options = new ProjectBuildManifestLoader().Load(path)!.ServerAuthentication!;
            Assert.That(options.Mode, Is.EqualTo(Mode.OfflineActivation));
            Assert.That(options.Release, Is.EqualTo("alpha"));
        }
        finally { File.Delete(path); }
    }
}
