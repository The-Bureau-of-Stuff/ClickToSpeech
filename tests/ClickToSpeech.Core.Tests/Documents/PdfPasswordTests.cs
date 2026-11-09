using ClickToSpeech.Core.Documents;
using ClickToSpeech.Tests.Shared;

namespace ClickToSpeech.Core.Tests.Documents;

// Protected PDFs through both libraries, on real encrypted files. PdfPig reads the text; Windows
// opens the same file for OCR, and needs the password as well. The scans need a Windows language with
// text recognition installed, as the app itself does.
public sealed class PdfPasswordTests : IDisposable
{
    private const string UserPassword = "user secret";
    private const string OwnerPassword = "owner secret";

    private static readonly string[] TextLines =
    [
        "This protected page has a text layer of its own, written by",
        "the program that made it, and is read without recognition.",
    ];

    private static readonly string[] ScanLines =
    [
        "Please find attached your building agreement documents for the",
        "project. They need your signatures and initials where marked.",
    ];

    private readonly ScannedPdfFixture scans = new();

    public void Dispose() => scans.Dispose();

    // Catches the password not reaching PdfPig, or the owner password not being accepted.
    [Theory]
    [InlineData(PdfEncryption.Rc4, UserPassword)]
    [InlineData(PdfEncryption.Rc4, OwnerPassword)]
    [InlineData(PdfEncryption.Aes128, UserPassword)]
    [InlineData(PdfEncryption.Aes128, OwnerPassword)]
    [InlineData(PdfEncryption.Aes256, UserPassword)]
    [InlineData(PdfEncryption.Aes256, OwnerPassword)]
    public void ReadBlocks_TheRightPassword_ReadsTheText(PdfEncryption encryption, string password)
    {
        string path = WriteProtected(encryption, UserPassword, new EncryptedPdfPage(TextLines));

        Assert.Equal(string.Join(' ', TextLines), Assert.Single(PdfReader.ReadBlocks(path, password: password)).Text);
    }

    // Catches the exception the app tells apart turning back into a "damaged" InvalidDataException.
    [Theory]
    [InlineData(PdfEncryption.Rc4, null)]
    [InlineData(PdfEncryption.Rc4, "wrong")]
    [InlineData(PdfEncryption.Aes128, null)]
    [InlineData(PdfEncryption.Aes128, "wrong")]
    [InlineData(PdfEncryption.Aes256, null)]
    [InlineData(PdfEncryption.Aes256, "wrong")]
    public void ReadBlocks_NoOrAWrongPassword_ThrowsPasswordException(PdfEncryption encryption, string? password)
    {
        string path = WriteProtected(encryption, UserPassword, new EncryptedPdfPage(TextLines));

        var exception = Assert.Throws<PdfPasswordException>(() => PdfReader.ReadBlocks(path, password: password));

        Assert.Contains(Path.GetFileName(path), exception.Message);
    }

    // Catches a permissions-only PDF being treated as locked: its empty user password opens it.
    [Theory]
    [InlineData(PdfEncryption.Rc4)]
    [InlineData(PdfEncryption.Aes128)]
    [InlineData(PdfEncryption.Aes256)]
    public void ReadBlocks_PermissionsOnly_OpensWithNoPassword(PdfEncryption encryption)
    {
        string path = WriteProtected(encryption, "", new EncryptedPdfPage(TextLines));

        Assert.Equal(string.Join(' ', TextLines), Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    // Catches the password going to PdfPig but not to Windows' PDF reader, where a protected scan then
    // fails at the OCR step.
    [Theory]
    [InlineData(PdfEncryption.Rc4, UserPassword)]
    [InlineData(PdfEncryption.Rc4, OwnerPassword)]
    [InlineData(PdfEncryption.Aes128, UserPassword)]
    [InlineData(PdfEncryption.Aes128, OwnerPassword)]
    public async Task ReadBlocks_ProtectedScan_ReachesOcrWithThePassword(PdfEncryption encryption, string password)
    {
        string path = WriteProtected(encryption, UserPassword, new EncryptedPdfPage([], await ScanAsync()));

        Assert.Equal(string.Join(' ', ScanLines), Assert.Single(PdfReader.ReadBlocks(path, password: password)).Text);
    }

    // Catches the no-password path handing Windows a password it wouldn't accept.
    [Fact]
    public async Task ReadBlocks_PermissionsOnlyScan_ReachesOcrWithNoPassword()
    {
        string path = WriteProtected(PdfEncryption.Rc4, "", new EncryptedPdfPage([], await ScanAsync()));

        Assert.Equal(string.Join(' ', ScanLines), Assert.Single(PdfReader.ReadBlocks(path)).Text);
    }

    // Windows can't open AES-256 with any password (0x80048040). Catches that failing the whole
    // document, as a COMException would, when PdfPig has already read its text.
    [Fact]
    public async Task ReadBlocks_Aes256WithTextAndAScan_ReadsTheTextAndLeavesTheScanEmpty()
    {
        string path = WriteProtected(
            PdfEncryption.Aes256, UserPassword, new EncryptedPdfPage(TextLines), new EncryptedPdfPage([], await ScanAsync()));

        Assert.Equal(string.Join(' ', TextLines), Assert.Single(PdfReader.ReadBlocks(path, password: UserPassword)).Text);
    }

    // Catches an AES-256 scan coming back as an empty document, which the app would blame on a missing
    // language or the file.
    [Theory]
    [InlineData(UserPassword, UserPassword)]
    [InlineData("", null)]
    public async Task ReadBlocks_Aes256WithNoText_ThrowsEncryptionNotSupported(string userPassword, string? password)
    {
        string path = WriteProtected(PdfEncryption.Aes256, userPassword, new EncryptedPdfPage([], await ScanAsync()));

        Assert.Throws<PdfEncryptionNotSupportedException>(() => PdfReader.ReadBlocks(path, password: password));
    }

    // Catches the command line's catch letting a protected PDF through as a crash.
    [Fact]
    public void IsUnreadableDocument_ThePdfExceptions_AreUnreadable()
    {
        Assert.True(DocumentReader.IsUnreadableDocument(new PdfPasswordException("a.pdf", new Exception())));
        Assert.True(DocumentReader.IsUnreadableDocument(new PdfEncryptionNotSupportedException("a.pdf", new Exception())));
    }

    private string WriteProtected(PdfEncryption encryption, string userPassword, params EncryptedPdfPage[] pages)
    {
        string path = Path.Combine(scans.Folder, $"protected-{Guid.NewGuid()}.pdf");
        EncryptedPdfFixture.Write(path, encryption, userPassword, OwnerPassword, pages);
        return path;
    }

    private async Task<GrayPicture> ScanAsync() =>
        await EncryptedPdfFixture.GrayFromPngAsync(await ScannedPdfFixture.RenderPngAsync(scans.WriteTypeset(ScanLines)));
}
