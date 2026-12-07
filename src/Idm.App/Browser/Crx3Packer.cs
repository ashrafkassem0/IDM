using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Idm.App.Browser;

/// <summary>
/// Packs a Chrome extension directory into a CRX3 file.
/// The extension id is the Chrome encoding of the public key.
/// </summary>
public static class Crx3Packer
{
    private static readonly byte[] SignedDataPrefix = "CRX3 SignedData\0"u8.ToArray();

    /// <summary>Creates a new RSA key and returns its XML, including the private key.</summary>
    public static string CreateKeyXml()
    {
        using var rsa = RSA.Create(2048);
        return rsa.ToXmlString(includePrivateParameters: true);
    }

    /// <summary>Chrome extension id for the public key stored in <paramref name="keyXml"/>.</summary>
    public static string ExtensionId(string keyXml)
    {
        using var rsa = RSA.Create();
        rsa.FromXmlString(keyXml);
        return ExtensionId(rsa.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Chrome extension id. Each nibble of the first 16 hash bytes becomes a letter from a to p.</summary>
    public static string ExtensionId(byte[] subjectPublicKeyInfo)
    {
        ArgumentNullException.ThrowIfNull(subjectPublicKeyInfo);
        var hash = SHA256.HashData(subjectPublicKeyInfo);
        var chars = new char[32];
        for (var index = 0; index < 16; index++)
        {
            chars[index * 2] = (char)('a' + (hash[index] >> 4));
            chars[(index * 2) + 1] = (char)('a' + (hash[index] & 0x0F));
        }

        return new string(chars);
    }

    /// <summary>
    /// Writes a CRX3 package for <paramref name="extensionDirectory"/> using <paramref name="keyXml"/>.
    /// The directory is zipped as it is. The caller puts the public key into the manifest before this call.
    /// </summary>
    public static void Pack(string extensionDirectory, string keyXml, string crxPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(extensionDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyXml);
        ArgumentException.ThrowIfNullOrWhiteSpace(crxPath);
        using var rsa = RSA.Create();
        rsa.FromXmlString(keyXml);
        var publicKey = rsa.ExportSubjectPublicKeyInfo();
        var signedHeader = SignedHeader(publicKey);
        var signature = rsa.SignData(SigningInput(signedHeader), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var header = FileHeader(publicKey, signature, signedHeader);

        var folder = Path.GetDirectoryName(crxPath);
        if (!string.IsNullOrEmpty(folder))
        {
            Directory.CreateDirectory(folder);
        }

        var zipPath = Path.Combine(Path.GetTempPath(), "idm-crx-" + Guid.NewGuid().ToString("N") + ".zip");
        ZipFile.CreateFromDirectory(extensionDirectory, zipPath);
        try
        {
            var zip = File.ReadAllBytes(zipPath);
            using var output = File.Create(crxPath);
            output.Write("Cr24"u8);
            output.Write(BitConverter.GetBytes(3));
            output.Write(BitConverter.GetBytes(header.Length));
            output.Write(header);
            output.Write(zip);
        }
        finally
        {
            File.Delete(zipPath);
        }
    }

    /// <summary>Base64 public key embedded in the extension manifest.</summary>
    public static string PublicKeyBase64(string keyXml)
    {
        using var rsa = RSA.Create();
        rsa.FromXmlString(keyXml);
        return Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
    }

    private static byte[] SigningInput(byte[] signedHeader)
    {
        var size = BitConverter.GetBytes(signedHeader.Length);
        var input = new byte[SignedDataPrefix.Length + size.Length + signedHeader.Length];
        SignedDataPrefix.CopyTo(input, 0);
        size.CopyTo(input, SignedDataPrefix.Length);
        signedHeader.CopyTo(input, SignedDataPrefix.Length + size.Length);
        return input;
    }

    private static byte[] SignedHeader(byte[] publicKey)
    {
        var hash = SHA256.HashData(publicKey);
        var id = hash.AsSpan(0, 16).ToArray();
        return LengthDelimited(1, id);
    }

    private static byte[] FileHeader(byte[] publicKey, byte[] signature, byte[] signedHeader)
    {
        var proof = Concat(LengthDelimited(1, publicKey), LengthDelimited(2, signature));
        return Concat(LengthDelimited(2, proof), LengthDelimited(10000, signedHeader));
    }

    private static byte[] LengthDelimited(int fieldNumber, byte[] payload)
    {
        var tag = (ulong)((fieldNumber << 3) | 2);
        using var stream = new MemoryStream();
        WriteVarint(stream, tag);
        WriteVarint(stream, (ulong)payload.Length);
        stream.Write(payload);
        return stream.ToArray();
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        while (value >= 0x80)
        {
            stream.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }

        stream.WriteByte((byte)value);
    }

    private static byte[] Concat(byte[] left, byte[] right)
    {
        var combined = new byte[left.Length + right.Length];
        left.CopyTo(combined, 0);
        right.CopyTo(combined, left.Length);
        return combined;
    }
}
