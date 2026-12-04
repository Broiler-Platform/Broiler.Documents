using System.IO.Compression;
using Broiler.Documents.Packaging;

namespace Broiler.Documents.Tests;

public sealed class ZipPrefixScannerTests
{
    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    public void A_Part_Can_Be_Recognized_From_The_Complete_Name_Alone(int adjustment, bool found)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (Stream entry = archive.CreateEntry("padding.bin", CompressionLevel.NoCompression).Open())
                entry.Write("padding"u8);
            using (Stream entry = archive.CreateEntry("Folder/Part.xml", CompressionLevel.NoCompression).Open())
                entry.Write("<part/>"u8);
        }

        ReadOnlySpan<byte> archiveBytes = buffer.ToArray();
        int firstNameEnd = archiveBytes.IndexOf("padding.bin"u8) + "padding.bin"u8.Length;
        int targetNameEnd = archiveBytes.IndexOf("Folder/Part.xml"u8) + "Folder/Part.xml"u8.Length;

        ZipPartPrefixInfo result = ZipPrefixScanner.InspectForPart(
            archiveBytes[..(targetNameEnd + adjustment)], "folder/part.xml");

        Assert.Equal(found, result.HasTargetPart);
        Assert.Equal(found ? targetNameEnd : firstNameEnd, result.BytesConsumed);
    }
}
