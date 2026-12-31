using System.Buffers.Binary;
using System.Security.Cryptography;
using System.IO.Compression;
using System.Text;
using IgdrasilEngine.Engine.IO;
using IgdrasilEngine.Engine.Utils;
using IgdrasilEngine.Engine.Utils.Compression;

namespace IgdrasilEngine.Editor.Build;

public sealed class AssemblyBundleWriter
{
    public void Write(
        string outputFilePath,
        IReadOnlyList<string> assemblyPaths,
        bool encrypt,
        string? secret,
        CompressionLevel compressionLevel = CompressionLevel.Optimal) =>
        Write(outputFilePath, assemblyPaths, encrypt, secret, null, null, compressionLevel);

    internal void Write(string outputFilePath, IReadOnlyList<string> assemblyPaths, bool encrypt,
        string? secret, uint? steamAppId, uint? steamDepotId, CompressionLevel compressionLevel = CompressionLevel.Optimal,
        byte[]? releaseKey = null)
    {
        SteamworksSdk.ValidateBundle(steamAppId, steamDepotId, encrypt);
        Directory.CreateDirectory(Path.GetDirectoryName(outputFilePath)
                                  ?? throw new InvalidOperationException("Bundle output directory is missing."));

        using var dataStream = new MemoryStream();
        using (var writer = new BinaryWriter(dataStream, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(assemblyPaths.Count);
            foreach (var assemblyPath in assemblyPaths)
                new PackedAssembly(assemblyPath).Save(writer);
            writer.Flush();
        }

        dataStream.Position = 0;
        using var compressed = CompressionHelper.Compress(dataStream, compressionLevel, CompressionMethod.Brotli);
        using var stream = File.Open(outputFilePath, FileMode.Create, FileAccess.Write, FileShare.None);

        if (encrypt)
        {
            if (string.IsNullOrWhiteSpace(secret))
                throw new InvalidOperationException("Bundle secret must be provided when encryption is enabled.");

            var localKey = CreateBundleKey(secret, steamAppId, steamDepotId);
            using var protectedContent = releaseKey == null ? null : Protect(compressed, localKey, releaseKey);
            using var encrypted = EncryptionHelper.AesEncrypt(
                protectedContent ?? compressed,
                localKey,
                EncryptionHelper.AesCreateIV(secret));
            encrypted.Position = 0;
            encrypted.CopyTo(stream);
            return;
        }

        compressed.Position = 0;
        compressed.CopyTo(stream);
    }

    private static MemoryStream Protect(Stream compressed, byte[] localKey, byte[] releaseKey)
    {
        // The asset key is available only after both layers have been opened.
        using var payload = new MemoryStream();
        payload.Write(HMACSHA256.HashData(releaseKey, localKey));
        compressed.CopyTo(payload);
        return new MemoryStream(IgdrasilEngine.Engine.Authentication.ReleaseContent.Seal(releaseKey, payload.ToArray(), false));
    }

    internal static byte[] CreateBundleKey(string secret, uint? steamAppId, uint? steamDepotId)
    {
        SteamworksSdk.ValidateBundle(steamAppId, steamDepotId, true);
        var root = EncryptionHelper.AesCreateKey(secret);
        if (steamAppId is not { } id) return root;
        Span<byte> context = stackalloc byte[9];
        BinaryPrimitives.WriteUInt32LittleEndian(context, id);
        BinaryPrimitives.WriteUInt32LittleEndian(context[4..], steamDepotId!.Value);
        context[8] = 1; // The launcher requires BIsSubscribed() to succeed.
        return HMACSHA256.HashData(root, context);
    }
}
