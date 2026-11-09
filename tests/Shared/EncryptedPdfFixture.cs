using System.IO.Compression;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace ClickToSpeech.Tests.Shared;

public enum PdfEncryption
{
    // RC4, 128-bit key: /V 2 /R 3.
    Rc4,

    // AES, 128-bit key: /V 4 /R 4.
    Aes128,

    // AES, 256-bit key: /V 5 /R 6.
    Aes256,
}

// One page: a text layer, or a picture alone, as a copier's scan is.
internal sealed record EncryptedPdfPage(string[] Lines, GrayPicture? Scan = null);

internal sealed record GrayPicture(int Width, int Height, byte[] Pixels);

// Writes password-protected PDFs by hand, since PdfPig's builder doesn't encrypt: every stream and
// string, under the standard security handler. An empty userPassword gives the permissions-only case.
// Compiled into both test projects. Latin-1 throughout, so encrypted bytes survive one char per byte.
internal static class EncryptedPdfFixture
{
    private const int Permissions = -4;

    private static readonly byte[] PasswordPadding = Convert.FromHexString(
        "28BF4E5E4E758A4164004E56FFFA01082E2E00B6D0683E802F0CA9FE6453697A");

    private static readonly byte[] AesSalt = "sAlT"u8.ToArray();

    public static void Write(
        string path,
        PdfEncryption encryption,
        string userPassword,
        string ownerPassword,
        params EncryptedPdfPage[] pages)
    {
        byte[] fileId = MD5.HashData(Encoding.ASCII.GetBytes(path));
        (string encryptDictionary, byte[] key) = encryption == PdfEncryption.Aes256
            ? Aes256Dictionary(userPassword, ownerPassword)
            : LegacyDictionary(encryption, userPassword, ownerPassword, fileId);

        byte[] Encrypted(int objectNumber, byte[] plain) => encryption switch
        {
            PdfEncryption.Rc4 => Rc4(ObjectKey(key, objectNumber, aes: false), plain),
            PdfEncryption.Aes128 => AesCbcWithIv(ObjectKey(key, objectNumber, aes: true), plain),
            _ => AesCbcWithIv(key, plain),
        };

        string Stream(int objectNumber, string dictionaryEntries, byte[] plain)
        {
            byte[] body = Encrypted(objectNumber, plain);
            return $"<< {dictionaryEntries} /Length {body.Length} >>\nstream\n{Latin1(body)}\nendstream";
        }

        // 1 catalog, 2 pages, 3 font, 4 info, 5 encrypt; then page, contents and any picture.
        int nextObject = 6;
        var bodies = new SortedDictionary<int, string>
        {
            [1] = "<< /Type /Catalog /Pages 2 0 R >>",
            [3] = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
            [4] = $"<< /Title <{Convert.ToHexString(Encrypted(4, Encoding.ASCII.GetBytes("Protected fixture")))}> >>",
            [5] = encryptDictionary,
        };

        var kids = new List<string>();
        foreach (EncryptedPdfPage page in pages)
        {
            int pageObject = nextObject++;
            int contentsObject = nextObject++;
            kids.Add($"{pageObject} 0 R");
            string pictureResource = "";
            string contents = string.Concat(page.Lines.Select((line, index) =>
                $"BT /F1 12 Tf 60 {700 - index * 15} Td ({line}) Tj ET\n"));
            if (page.Scan is GrayPicture picture)
            {
                int pictureObject = nextObject++;
                pictureResource = $"/XObject << /Scan {pictureObject} 0 R >>";
                contents += "q 595 0 0 842 0 0 cm /Scan Do Q\n";
                bodies[pictureObject] = Stream(
                    pictureObject,
                    $"/Type /XObject /Subtype /Image /Width {picture.Width} /Height {picture.Height} " +
                        "/ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode",
                    Deflated(picture.Pixels));
            }

            bodies[pageObject] =
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents {contentsObject} 0 R " +
                $"/Resources << /Font << /F1 3 0 R >> {pictureResource} >> >>";
            bodies[contentsObject] = Stream(contentsObject, "", Encoding.ASCII.GetBytes(contents));
        }

        bodies[2] = $"<< /Type /Pages /Count {pages.Length} /Kids [{string.Join(' ', kids)}] >>";

        var file = new StringBuilder("%PDF-1.7\n");
        var offsets = new SortedDictionary<int, int>();
        foreach ((int number, string body) in bodies)
        {
            offsets[number] = file.Length;
            file.Append($"{number} 0 obj\n{body}\nendobj\n");
        }

        int xref = file.Length;
        file.Append($"xref\n0 {bodies.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets.Values)
        {
            file.Append($"{offset:D10} 00000 n \n");
        }

        string id = Convert.ToHexString(fileId);
        file.Append(
            $"trailer\n<< /Size {bodies.Count + 1} /Root 1 0 R /Info 4 0 R /Encrypt 5 0 R /ID [<{id}> <{id}>] >>\n" +
            $"startxref\n{xref}\n%%EOF\n");
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(file.ToString()));
    }

    public static async Task<GrayPicture> GrayFromPngAsync(byte[] png)
    {
        using var source = new InMemoryRandomAccessStream();
        await source.WriteAsync(png.AsBuffer());
        source.Seek(0);
        BitmapDecoder decoder = await BitmapDecoder.CreateAsync(source);
        PixelDataProvider pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] bgra = pixels.DetachPixelData();
        var gray = new byte[bgra.Length / 4];
        for (int i = 0; i < gray.Length; i++)
        {
            gray[i] = bgra[i * 4 + 1];
        }

        return new GrayPicture((int)decoder.PixelWidth, (int)decoder.PixelHeight, gray);
    }

    private static string Latin1(byte[] bytes) => Encoding.Latin1.GetString(bytes);

    private static byte[] Deflated(byte[] plain)
    {
        using var output = new MemoryStream();
        using (var deflate = new ZLibStream(output, CompressionLevel.Optimal))
        {
            deflate.Write(plain);
        }

        return output.ToArray();
    }

    // ISO 32000-1 7.6.3, algorithms 2, 3 and 5.
    private static (string Dictionary, byte[] Key) LegacyDictionary(
        PdfEncryption encryption, string userPassword, string ownerPassword, byte[] fileId)
    {
        byte[] owner = OwnerValue(userPassword, ownerPassword);
        byte[] key = EncryptionKey(userPassword, owner, fileId);
        string version = encryption == PdfEncryption.Rc4
            ? "/V 2 /R 3 /Length 128"
            : "/V 4 /R 4 /Length 128 /CF << /StdCF << /CFM /AESV2 /AuthEvent /DocOpen /Length 16 >> >> " +
                "/StmF /StdCF /StrF /StdCF";
        string hexOwner = Convert.ToHexString(owner);
        string hexUser = Convert.ToHexString(UserValue(key, fileId));
        return ($"<< /Filter /Standard {version} /P {Permissions} /O <{hexOwner}> /U <{hexUser}> >>", key);
    }

    private static byte[] Padded(string password) =>
        [.. Encoding.Latin1.GetBytes(password).Concat(PasswordPadding).Take(32)];

    // Algorithm 3.
    private static byte[] OwnerValue(string userPassword, string ownerPassword)
    {
        byte[] hash = MD5.HashData(Padded(ownerPassword));
        for (int i = 0; i < 50; i++)
        {
            hash = MD5.HashData(hash);
        }

        return Rc4Rounds(hash, Padded(userPassword));
    }

    // Algorithm 2.
    private static byte[] EncryptionKey(string userPassword, byte[] owner, byte[] fileId)
    {
        byte[] hash = MD5.HashData([.. Padded(userPassword), .. owner, .. BitConverter.GetBytes(Permissions), .. fileId]);
        for (int i = 0; i < 50; i++)
        {
            hash = MD5.HashData(hash);
        }

        return hash;
    }

    // Algorithm 5: the last 16 bytes are arbitrary padding.
    private static byte[] UserValue(byte[] key, byte[] fileId) =>
        [.. Rc4Rounds(key, MD5.HashData([.. PasswordPadding, .. fileId])), .. new byte[16]];

    // RC4 with the key, then 19 more passes with each key byte XORed with the pass number.
    private static byte[] Rc4Rounds(byte[] key, byte[] data)
    {
        byte[] result = Rc4(key, data);
        for (byte pass = 1; pass <= 19; pass++)
        {
            result = Rc4([.. key.Select(b => (byte)(b ^ pass))], result);
        }

        return result;
    }

    // Algorithm 1: each object's strings and streams under a key mixed with its number.
    private static byte[] ObjectKey(byte[] key, int objectNumber, bool aes)
    {
        byte[] number = [(byte)objectNumber, (byte)(objectNumber >> 8), (byte)(objectNumber >> 16), 0, 0];
        return MD5.HashData(aes ? [.. key, .. number, .. AesSalt] : [.. key, .. number]);
    }

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        byte[] state = [.. Enumerable.Range(0, 256).Select(i => (byte)i)];
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + state[i] + key[i % key.Length]) & 0xFF;
            (state[i], state[j]) = (state[j], state[i]);
        }

        var output = new byte[data.Length];
        for (int n = 0, i = 0, j = 0; n < data.Length; n++)
        {
            i = (i + 1) & 0xFF;
            j = (j + state[i]) & 0xFF;
            (state[i], state[j]) = (state[j], state[i]);
            output[n] = (byte)(data[n] ^ state[(state[i] + state[j]) & 0xFF]);
        }

        return output;
    }

    // A random initial vector, then the data, as PDF stores AES.
    private static byte[] AesCbcWithIv(byte[] key, byte[] plain)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        byte[] iv = RandomNumberGenerator.GetBytes(16);
        return [.. iv, .. aes.EncryptCbc(plain, iv)];
    }

    // ISO 32000-2 7.6.4.4: a random file key, wrapped once under each password.
    private static (string Dictionary, byte[] Key) Aes256Dictionary(string userPassword, string ownerPassword)
    {
        byte[] fileKey = RandomNumberGenerator.GetBytes(32);
        byte[] userBytes = Encoding.UTF8.GetBytes(userPassword);
        byte[] ownerBytes = Encoding.UTF8.GetBytes(ownerPassword);

        byte[] userValidationSalt = RandomNumberGenerator.GetBytes(8);
        byte[] userKeySalt = RandomNumberGenerator.GetBytes(8);
        byte[] user = [.. Hash2B(userBytes, userValidationSalt, []), .. userValidationSalt, .. userKeySalt];
        byte[] userEncrypted = AesCbcNoPadding(Hash2B(userBytes, userKeySalt, []), fileKey);

        byte[] ownerValidationSalt = RandomNumberGenerator.GetBytes(8);
        byte[] ownerKeySalt = RandomNumberGenerator.GetBytes(8);
        byte[] owner = [.. Hash2B(ownerBytes, ownerValidationSalt, user), .. ownerValidationSalt, .. ownerKeySalt];
        byte[] ownerEncrypted = AesCbcNoPadding(Hash2B(ownerBytes, ownerKeySalt, user), fileKey);

        byte[] permissions = new byte[16];
        BitConverter.GetBytes((long)Permissions).CopyTo(permissions, 0);
        permissions[8] = (byte)'T';
        "adb"u8.CopyTo(permissions.AsSpan(9));
        using var aes = Aes.Create();
        aes.Key = fileKey;
        byte[] perms = aes.EncryptEcb(permissions, PaddingMode.None);

        return (
            "<< /Filter /Standard /V 5 /R 6 /Length 256 " +
                "/CF << /StdCF << /CFM /AESV3 /AuthEvent /DocOpen /Length 32 >> >> /StmF /StdCF /StrF /StdCF " +
                $"/P {Permissions} /O <{Convert.ToHexString(owner)}> /U <{Convert.ToHexString(user)}> " +
                $"/OE <{Convert.ToHexString(ownerEncrypted)}> /UE <{Convert.ToHexString(userEncrypted)}> " +
                $"/Perms <{Convert.ToHexString(perms)}> >>",
            fileKey);
    }

    private static byte[] AesCbcNoPadding(byte[] key, byte[] plain)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return aes.EncryptCbc(plain, new byte[16], PaddingMode.None);
    }

    // Algorithm 2.B of ISO 32000-2.
    private static byte[] Hash2B(byte[] password, byte[] salt, byte[] userValue)
    {
        byte[] hash = SHA256.HashData([.. password, .. salt, .. userValue]);
        for (int round = 0; ; round++)
        {
            byte[] once = [.. password, .. hash, .. userValue];
            byte[] repeated = [.. Enumerable.Repeat(once, 64).SelectMany(bytes => bytes)];
            using var aes = Aes.Create();
            aes.Key = hash[..16];
            byte[] encrypted = aes.EncryptCbc(repeated, hash[16..32], PaddingMode.None);
            hash = (encrypted.Take(16).Sum(b => b) % 3) switch
            {
                0 => SHA256.HashData(encrypted),
                1 => SHA384.HashData(encrypted),
                _ => SHA512.HashData(encrypted),
            };

            if (round >= 63 && encrypted[^1] <= round - 31)
            {
                return hash[..32];
            }
        }
    }
}
