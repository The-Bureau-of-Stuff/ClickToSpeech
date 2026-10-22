using System.Runtime.InteropServices;
using System.Text;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace ClickToSpeech.Core.Audio;

// Spec §4.4's metadata, so the file shows properly on a phone. TrackNumber 0 writes none; it is
// set for one file per document, so a player keeps the list's order.
public sealed record AudioTags(string Title, string Artist, uint TrackNumber = 0)
{
    // The product name, which is not localised.
    public const string Album = "ClickTo: Speech";

    public async Task WriteToAsync(string path, AudioFormat format)
    {
        if (format == AudioFormat.Wav)
        {
            AppendWavInfo(path);
            return;
        }

        // Windows' own property handlers write ID3 for MP3 and the iTunes atoms for M4A.
        StorageFile file = await StorageFile.GetFileFromPathAsync(path);
        MusicProperties properties = await file.Properties.GetMusicPropertiesAsync();
        properties.Title = Title;
        properties.Artist = Artist;
        properties.Album = Album;
        properties.TrackNumber = TrackNumber;
        await properties.SavePropertiesAsync();
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetACP();

    // Windows' WAV property handler refuses writes (UnauthorizedAccessException, measured) but
    // reads a RIFF LIST/INFO chunk: INAM title, IART artist, IPRD album, ITRK track. Appended after
    // the data chunk, which WavFileWriter always leaves word-aligned, and the RIFF size patched.
    // It reads the text in the system's ANSI code page (measured: UTF-8 "Café" came back as
    // "CafÃ©") and ignores an ID3 chunk, the one Unicode alternative, so a character outside that
    // code page is written as "?".
    private void AppendWavInfo(string path)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding ansi = Encoding.GetEncoding((int)GetACP());
        using var info = new MemoryStream();
        info.Write("INFO"u8);
        WriteInfoText(info, "INAM", Title, ansi);
        WriteInfoText(info, "IART", Artist, ansi);
        WriteInfoText(info, "IPRD", Album, ansi);
        if (TrackNumber > 0)
        {
            WriteInfoText(info, "ITRK", TrackNumber.ToString(), ansi);
        }

        using FileStream wav = File.Open(path, FileMode.Open, FileAccess.ReadWrite);
        using var writer = new BinaryWriter(wav, Encoding.ASCII, leaveOpen: true);
        wav.Seek(0, SeekOrigin.End);
        writer.Write("LIST"u8);
        writer.Write((int)info.Length);
        writer.Write(info.GetBuffer(), 0, (int)info.Length);
        wav.Position = 4;
        writer.Write((int)(wav.Length - 8));
    }

    // Each text is null-terminated and padded to an even length, as RIFF requires.
    private static void WriteInfoText(Stream info, string id, string text, Encoding ansi)
    {
        byte[] bytes = ansi.GetBytes(text + "\0");
        info.Write(Encoding.ASCII.GetBytes(id));
        info.Write(BitConverter.GetBytes(bytes.Length));
        info.Write(bytes);
        if (bytes.Length % 2 == 1)
        {
            info.WriteByte(0);
        }
    }
}
