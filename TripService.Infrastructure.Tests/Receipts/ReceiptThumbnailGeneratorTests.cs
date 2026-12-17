using SkiaSharp;
using TripService.Application.Receipts;
using TripService.Infrastructure.Receipts;

namespace TripService.Infrastructure.Tests.Receipts;

public sealed class ReceiptThumbnailGeneratorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidImage_IsResizedAndReturnedAsBoundedJpeg(bool png)
    {
        using var source = new SKBitmap(1200, 600);
        source.Erase(new SKColor(100, 150, 200, 255));
        using var input = new MemoryStream(Encode(source, png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg));

        var bytes = await new ReceiptThumbnailGenerator().GenerateAsync(input, default);
        Assert.InRange(bytes.Length, 1, ReceiptThumbnailLimits.MaxThumbnailBytes);
        Assert.Equal(new byte[] { 255, 216, 255 }, bytes[..3]);

        using var result = SKBitmap.Decode(bytes)
            ?? throw new InvalidOperationException("Failed to decode generated thumbnail.");
        Assert.Equal(800, result.Width);
        Assert.Equal(400, result.Height);
        Assert.DoesNotContain("Exif", System.Text.Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public async Task TransparentPng_GetsWhiteBackgroundAndIsNotUpscaled()
    {
        using var source = new SKBitmap(16, 8);
        source.Erase(SKColors.Transparent);
        using var input = new MemoryStream(Encode(source, SKEncodedImageFormat.Png));

        var bytes = await new ReceiptThumbnailGenerator().GenerateAsync(input, default);
        using var result = SKBitmap.Decode(bytes)
            ?? throw new InvalidOperationException("Failed to decode generated thumbnail.");
        Assert.Equal(16, result.Width);
        Assert.Equal(8, result.Height);
        var pixel = result.GetPixel(0, 0);
        Assert.InRange((int)pixel.Red, 240, 255);
        Assert.InRange((int)pixel.Green, 240, 255);
        Assert.InRange((int)pixel.Blue, 240, 255);
    }

    [Theory]
    [InlineData(0, 400, "INVALID_RECEIPT_FILE")]
    [InlineData(12, 415, "UNSUPPORTED_RECEIPT_TYPE")]
    [InlineData(10485761, 413, "RECEIPT_TOO_LARGE")]
    public async Task InvalidFile_ReturnsAgreedError(int length, int status, string code)
    {
        using var input = new MemoryStream(new byte[length]);
        var error = await Assert.ThrowsAsync<ReceiptThumbnailException>(() =>
            new ReceiptThumbnailGenerator().GenerateAsync(input, default));
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(code, error.ErrorCode);
    }

    [Fact]
    public async Task FakeJpegSignature_IsRejectedByDecoder()
    {
        using var input = new MemoryStream(new byte[] { 255, 216, 255, 1, 2, 3, 4, 5 });
        var error = await Assert.ThrowsAsync<ReceiptThumbnailException>(() =>
            new ReceiptThumbnailGenerator().GenerateAsync(input, default));
        Assert.Equal(400, error.StatusCode);
    }

    [Fact]
    public async Task TooWideImage_IsRejected()
    {
        using var source = new SKBitmap(ReceiptThumbnailLimits.MaxImageSide + 1, 1);
        source.Erase(SKColors.White);
        using var input = new MemoryStream(Encode(source, SKEncodedImageFormat.Png));
        var error = await Assert.ThrowsAsync<ReceiptThumbnailException>(() =>
            new ReceiptThumbnailGenerator().GenerateAsync(input, default));
        Assert.Equal(413, error.StatusCode);
    }

    [Fact]
    public async Task ExifOrientation_IsAppliedAndMetadataIsRemoved()
    {
        using var source = new SKBitmap(120, 60);
        source.Erase(SKColors.Blue);
        using (var canvas = new SKCanvas(source))
        using (var paint = new SKPaint { Color = SKColors.Red })
        {
            canvas.DrawRect(0, 0, 60, 60, paint);
            canvas.Flush();
        }

        byte[] jpeg = Encode(source, SKEncodedImageFormat.Jpeg);
        // JPEG APP1 EXIF, little-endian TIFF, IFD0 orientation 6 (90 degrees clockwise).
        byte[] app1 =
        [
            0xff, 0xe1, 0, 0x22, 0x45, 0x78, 0x69, 0x66, 0, 0,
            0x49, 0x49, 0x2a, 0, 8, 0, 0, 0, 1, 0,
            0x12, 1, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0
        ];
        byte[] oriented = [..jpeg[..2], ..app1, ..jpeg[2..]];
        using var input = new MemoryStream(oriented);
        var bytes = await new ReceiptThumbnailGenerator().GenerateAsync(input, default);

        using var result = SKBitmap.Decode(bytes)
            ?? throw new InvalidOperationException("Failed to decode generated thumbnail.");
        Assert.Equal(60, result.Width);
        Assert.Equal(120, result.Height);
        Assert.True(result.GetPixel(30, 20).Red > 200);
        Assert.True(result.GetPixel(30, 100).Blue > 200);
        using var encoded = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(encoded)
            ?? throw new InvalidOperationException("Failed to read generated JPEG.");
        Assert.Equal(SKEncodedOrigin.TopLeft, codec.EncodedOrigin);
        Assert.DoesNotContain("Exif", System.Text.Encoding.ASCII.GetString(bytes));
    }

    [Fact]
    public async Task TruncatedPng_IsRejected()
    {
        using var source = new SKBitmap(16, 8);
        source.Erase(SKColors.White);
        var png = Encode(source, SKEncodedImageFormat.Png);
        // Remove the IEND chunk.
        using var input = new MemoryStream(png[..^12]);
        var error = await Assert.ThrowsAsync<ReceiptThumbnailException>(() =>
            new ReceiptThumbnailGenerator().GenerateAsync(input, default));
        Assert.Equal(400, error.StatusCode);
        Assert.Equal("INVALID_RECEIPT_FILE", error.ErrorCode);
    }

    [Fact]
    public async Task PngWithAnimationChunk_IsRejected()
    {
        using var source = new SKBitmap(16, 8);
        source.Erase(SKColors.White);
        var png = Encode(source, SKEncodedImageFormat.Png);
        // acTL chunk: two frames, infinite loops, CRC calculated over type+data.
        byte[] acTL = [0, 0, 0, 8, 97, 99, 84, 76, 0, 0, 0, 2, 0, 0, 0, 0, 0xf3, 0x8d, 0x93, 0x70];
        // Insert immediately after IHDR to simulate an animation even if the decoder
        // would otherwise accept the static first image.
        using var input = new MemoryStream([..png[..33], ..acTL, ..png[33..]]);
        var error = await Assert.ThrowsAsync<ReceiptThumbnailException>(() =>
            new ReceiptThumbnailGenerator().GenerateAsync(input, default));
        Assert.Equal(400, error.StatusCode);
        Assert.Equal("INVALID_RECEIPT_FILE", error.ErrorCode);
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using var data = bitmap.Encode(format, 100)
            ?? throw new InvalidOperationException("Failed to encode test receipt.");
        return data.ToArray();
    }
}
