using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace IgdrasilEngine.Engine.Authentication;

/// <summary>Authenticated bundle format shared by the packager and runtime.</summary>
public static class ReleaseContent
{
    public const string AssetKeySlot = "Igdrasil.ReleaseAssetKey";
    public static ReadOnlySpan<byte> Magic => "IGAE1"u8;

    public static byte[] DeriveKey(byte[] master, uint app, uint depot, string release, ServerAuthenticationMode mode)
    {
        if (master.Length != 32) throw new ArgumentException("Expected 32-byte content secret.");
        return HMACSHA256.HashData(master, Encoding.UTF8.GetBytes(FormattableString.Invariant(
            $"Igdrasil/v1/{app}/{depot}/{release}/{mode}")));
    }

    public static byte[] Seal(byte[] key, byte[] data, bool assets)
    {
        var output = new byte[checked(37 + data.Length)];
        Magic.CopyTo(output);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(5), data.Length);
        RandomNumberGenerator.Fill(output.AsSpan(9, 12));
        using var aes = new AesGcm(key, 16);
        aes.Encrypt(output.AsSpan(9, 12), data, output.AsSpan(37), output.AsSpan(21, 16),
            assets ? "assets/v1"u8 : "assemblies/v1"u8);
        return output;
    }

    public static byte[] Open(byte[] key, Stream input, bool assets)
    {
        Span<byte> header = stackalloc byte[37];
        input.ReadExactly(header);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header[5..]);
        if (!header.StartsWith(Magic) || length < 0 || length > input.Length - input.Position)
            throw new InvalidDataException("Invalid encrypted content header.");
        var ciphertext = new byte[length];
        input.ReadExactly(ciphertext);
        var data = new byte[length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(header.Slice(9, 12), ciphertext, header[21..], data,
            assets ? "assets/v1"u8 : "assemblies/v1"u8);
        return data;
    }
}
