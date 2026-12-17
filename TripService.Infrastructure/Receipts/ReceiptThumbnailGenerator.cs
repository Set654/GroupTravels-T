using System.Buffers.Binary;
using SkiaSharp;
using TripService.Application.Receipts;

namespace TripService.Infrastructure.Receipts;

public sealed class ReceiptThumbnailGenerator : IReceiptThumbnailGenerator
{
    // Do not decode several 20 MP images in parallel inside a single API process.
    private static readonly SemaphoreSlim DecodeSlot = new(1, 1);
    private static readonly byte[] PngSignature = [137, 80, 78, 71, 13, 10, 26, 10];

    public async Task<byte[]> GenerateAsync(Stream image, CancellationToken ct)
    {
        if (!image.CanSeek || image.Length == 0)
            throw ReceiptThumbnailException.InvalidFile();
        if (image.Length > ReceiptThumbnailLimits.MaxFileBytes)
            throw ReceiptThumbnailException.TooLarge();

        await DecodeSlot.WaitAsync(ct);
        try
        {
            var bytes = new byte[checked((int)image.Length)];
            try
            {
                image.Position = 0;
                await image.ReadExactlyAsync(bytes.AsMemory(), ct);
            }
            catch (IOException)
            {
                throw ReceiptThumbnailException.InvalidFile();
            }

            return DecodeAndResize(bytes, ct);
        }
        finally
        {
            DecodeSlot.Release();
        }
    }

    private static byte[] DecodeAndResize(byte[] bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool jpeg = bytes.Length >= 3 && bytes[0] == 255 && bytes[1] == 216 && bytes[2] == 255;
        bool png = bytes.AsSpan().StartsWith(PngSignature);
        if (!jpeg && !png)
            throw ReceiptThumbnailException.UnsupportedType();

        // Some PNG decoders expose APNG as an ordinary static image. Reject animation
        // explicitly and require a complete chunk sequence before decoding.
        if (png)
            ValidatePngChunks(bytes);

        using var data = SKData.CreateCopy(bytes);
        using var codec = OpenCodec(data);
        if (codec.EncodedFormat != (jpeg ? SKEncodedImageFormat.Jpeg : SKEncodedImageFormat.Png))
            throw ReceiptThumbnailException.InvalidFile();

        // Inspect dimensions before allocating the decoded pixels.
        int width = codec.Info.Width, height = codec.Info.Height;
        ValidateDimensions(width, height);

        if (codec.FrameCount > 1)
            throw ReceiptThumbnailException.InvalidFile();

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888,
            codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        using var decoded = new SKBitmap(info);
        if (decoded.GetPixels() == IntPtr.Zero)
            throw ReceiptThumbnailException.GenerationFailed();

        try
        {
            if (codec.GetPixels(info, decoded.GetPixels()) != SKCodecResult.Success)
                throw ReceiptThumbnailException.InvalidFile();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw ReceiptThumbnailException.InvalidFile();
        }

        ct.ThrowIfCancellationRequested();
        // Draw into a fresh bitmap so no input EXIF or other metadata is retained.
        try
        {
            var origin = codec.EncodedOrigin;
            bool swapped = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
                or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
            int orientedWidth = swapped ? height : width;
            int orientedHeight = swapped ? width : height;
            double scale = Math.Min(1d, (double)ReceiptThumbnailLimits.MaxThumbnailSide /
                Math.Max(orientedWidth, orientedHeight));
            int targetWidth = Math.Max(1, (int)Math.Round(orientedWidth * scale));
            int targetHeight = Math.Max(1, (int)Math.Round(orientedHeight * scale));

            using var target = new SKBitmap(new SKImageInfo(targetWidth, targetHeight,
                SKColorType.Rgba8888, SKAlphaType.Opaque));
            if (target.GetPixels() == IntPtr.Zero)
                throw ReceiptThumbnailException.GenerationFailed();

            using (var canvas = new SKCanvas(target))
            {
                canvas.Clear(SKColors.White);
                canvas.SetMatrix(OrientationMatrix(origin, width, height,
                    targetWidth / (float)orientedWidth, targetHeight / (float)orientedHeight));
                canvas.DrawBitmap(decoded, new SKPoint(0, 0),
                    new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                canvas.Flush();
            }

            foreach (int quality in new[] { 80, 65, 50, 35 })
            {
                ct.ThrowIfCancellationRequested();
                using var output = target.Encode(SKEncodedImageFormat.Jpeg, quality);
                if (output is not null && output.Size > 0 &&
                    output.Size <= ReceiptThumbnailLimits.MaxThumbnailBytes)
                {
                    ct.ThrowIfCancellationRequested();
                    return output.ToArray();
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw ReceiptThumbnailException.GenerationFailed();
        }
        throw ReceiptThumbnailException.GenerationFailed();
    }

    private static SKCodec OpenCodec(SKData data)
    {
        try
        {
            return SKCodec.Create(data) ?? throw ReceiptThumbnailException.InvalidFile();
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw ReceiptThumbnailException.InvalidFile();
        }
    }

    private static void ValidatePngChunks(ReadOnlySpan<byte> bytes)
    {
        int position = PngSignature.Length;
        while (bytes.Length - position >= 12)
        {
            uint length = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(position, 4));
            if (length > (uint)(bytes.Length - position - 12))
                throw ReceiptThumbnailException.InvalidFile();

            var type = bytes.Slice(position + 4, 4);
            if (type.SequenceEqual("acTL"u8) || type.SequenceEqual("fcTL"u8) || type.SequenceEqual("fdAT"u8))
                throw ReceiptThumbnailException.InvalidFile();
            if (type.SequenceEqual("IEND"u8))
            {
                if (length != 0)
                    throw ReceiptThumbnailException.InvalidFile();
                return;
            }

            position += checked((int)length + 12);
        }
        throw ReceiptThumbnailException.InvalidFile();
    }

    // Map source pixel bounds to upright bounds for all eight EXIF orientations,
    // then scale along the upright axes.
    private static SKMatrix OrientationMatrix(SKEncodedOrigin origin, int width, int height,
        float scaleX, float scaleY)
    {
        (float a, float b, float c, float d, float e, float f) = origin switch
        {
            SKEncodedOrigin.TopRight => (-1f, 0f, width, 0f, 1f, 0f),
            SKEncodedOrigin.BottomRight => (-1f, 0f, width, 0f, -1f, height),
            SKEncodedOrigin.BottomLeft => (1f, 0f, 0f, 0f, -1f, height),
            SKEncodedOrigin.LeftTop => (0f, 1f, 0f, 1f, 0f, 0f),
            SKEncodedOrigin.RightTop => (0f, -1f, height, 1f, 0f, 0f),
            SKEncodedOrigin.RightBottom => (0f, -1f, height, -1f, 0f, width),
            SKEncodedOrigin.LeftBottom => (0f, 1f, 0f, -1f, 0f, width),
            _ => (1f, 0f, 0f, 0f, 1f, 0f)
        };
        return new SKMatrix(a * scaleX, b * scaleX, c * scaleX,
            d * scaleY, e * scaleY, f * scaleY, 0f, 0f, 1f);
    }

    private static void ValidateDimensions(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw ReceiptThumbnailException.InvalidFile();
        if (width > ReceiptThumbnailLimits.MaxImageSide || height > ReceiptThumbnailLimits.MaxImageSide ||
            (long)width * height > ReceiptThumbnailLimits.MaxImagePixels)
            throw ReceiptThumbnailException.TooLarge();
    }
}
