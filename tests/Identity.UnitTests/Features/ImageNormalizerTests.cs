using Identity.Infrastructure.Images;
using SkiaSharp;
using Xunit;

namespace Identity.UnitTests.Features;

/// <summary>Verifies that untrusted image uploads are bounded and normalized.</summary>
public sealed class ImageNormalizerTests
{
    /// <summary>Supported formats are decoded and resized into a PNG.</summary>
    /// <param name="format">The encoded input format.</param>
    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void NormalizesAllowedFormats(SKEncodedImageFormat format)
    {
        var input = CreateImage(80, 40, format);
        var result = ImageNormalizer.Normalize(input, 32);

        using var data = SKData.CreateCopy(result);
        using var codec = SKCodec.Create(data);
        Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat);
        Assert.Equal(32, codec.Info.Width);
        Assert.Equal(16, codec.Info.Height);
    }

    /// <summary>Rejects malformed data, oversized uploads, and disallowed formats.</summary>
    [Fact]
    public void RejectsInvalidAndUnsupportedImages()
    {
        Assert.Throws<InvalidImageException>(() => ImageNormalizer.Normalize([], 512));
        Assert.Throws<InvalidImageException>(() => ImageNormalizer.Normalize([1, 2, 3], 512));
        Assert.Throws<InvalidImageException>(() => ImageNormalizer.Normalize(new byte[ImageNormalizer.MaximumInputBytes + 1], 512));
        var gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");
        Assert.Throws<InvalidImageException>(() => ImageNormalizer.Normalize(gif, 512));
        var animatedWebp = Convert.FromBase64String(
            "UklGRsQAAABXRUJQVlA4WAoAAAACAAAAAQAAAQAAQU5JTQYAAAAAAAAAAABBTk1GSgAAAAAAAAAAAAEAAAEAAGQAAAJWUDggMgAAADABAJ0BKgIAAgABQCYloAADcAD+8ut///mwP/bz/wR6Af//0uD//pcH//S4P/SkAAAAQU5NRkYAAAAAAAAAAAABAAABAABkAAAAVlA4IC4AAAA0AQCdASoCAAIAAAAmJaAAA3AA/vtV4///S4P/+lwf/9Lg/9Lg//rV5Vesq6AA");
        Assert.Throws<InvalidImageException>(() => ImageNormalizer.Normalize(animatedWebp, 512));
    }

    /// <summary>Rejects encoded images whose dimensions exceed the input limit.</summary>
    [Fact]
    public void RejectsExcessiveDimensions()
    {
        var input = CreateImage(4097, 1, SKEncodedImageFormat.Png);
        Assert.Throws<InvalidImageException>(() => ImageNormalizer.Normalize(input, 512));
    }

    /// <summary>Rejects normalized output that cannot fit in a bounded image slot.</summary>
    [Fact]
    public void RejectsExcessiveNormalizedOutput()
    {
        const int dimension = 1536;
        using var bitmap = new SKBitmap(dimension, dimension, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var pixels = new byte[dimension * dimension * 4];
        new Random(42).NextBytes(pixels);
        for (var index = 3; index < pixels.Length; index += 4)
            pixels[index] = 255;
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bitmap.GetPixels(), pixels.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 90);
        Assert.True(jpeg.Size < ImageNormalizer.MaximumInputBytes);
        Assert.Throws<InvalidImageException>(() => ImageNormalizer.Normalize(jpeg.ToArray(), dimension));
    }

    /// <summary>Accepts the advertised maximum dimensions.</summary>
    [Fact]
    public void AcceptsMaximumDimensions()
    {
        var input = CreateImage(4096, 4096, SKEncodedImageFormat.Png);
        using var output = SKBitmap.Decode(ImageNormalizer.Normalize(input, 512));
        Assert.Equal(512, output.Width);
        Assert.Equal(512, output.Height);
    }

    /// <summary>Limits streamed uploads before decoding or buffering the entire body.</summary>
    [Fact]
    public async Task UploadReaderStopsAtTheByteLimit()
    {
        using var processor = new ImageUploadProcessor();
        using var valid = new MemoryStream(CreateImage(8, 4, SKEncodedImageFormat.Png));
        var result = await processor.ProcessAsync(valid, 512, CancellationToken.None);
        using var image = SKBitmap.Decode(result);
        Assert.Equal(8, image.Width);

        using var oversized = new MemoryStream(new byte[ImageNormalizer.MaximumInputBytes + 100]);
        await Assert.ThrowsAsync<InvalidImageException>(() => processor.ProcessAsync(oversized, 512, CancellationToken.None));
        Assert.Equal(ImageNormalizer.MaximumInputBytes + 1, oversized.Position);
    }

    /// <summary>Rejects excess concurrent uploads and frees capacity after failures.</summary>
    [Fact]
    public async Task UploadProcessingCapacityIsBounded()
    {
        using var processor = new ImageUploadProcessor();
        using var first = new BlockingStream();
        using var second = new BlockingStream();
        var firstTask = processor.ProcessAsync(first, 512, CancellationToken.None);
        var secondTask = processor.ProcessAsync(second, 512, CancellationToken.None);
        await Task.WhenAll(first.Started, second.Started);
        using var third = new MemoryStream(CreateImage(1, 1, SKEncodedImageFormat.Png));
        await Assert.ThrowsAsync<ImageProcessingBusyException>(() => processor.ProcessAsync(third, 512, CancellationToken.None));
        first.Unblock();
        second.Unblock();
        await Assert.ThrowsAsync<InvalidImageException>(() => firstTask);
        await Assert.ThrowsAsync<InvalidImageException>(() => secondTask);
        Assert.NotEmpty(await processor.ProcessAsync(third, 512, CancellationToken.None));
    }

    /// <summary>Applies EXIF orientation while discarding its metadata.</summary>
    /// <param name="orientation">The EXIF orientation value.</param>
    /// <param name="expectedCorners">The expected output corner colors in reading order.</param>
    [Theory]
    [InlineData(1, "ABCD")]
    [InlineData(2, "BADC")]
    [InlineData(3, "DCBA")]
    [InlineData(4, "CDAB")]
    [InlineData(5, "ACBD")]
    [InlineData(6, "CADB")]
    [InlineData(7, "DBCA")]
    [InlineData(8, "BDAC")]
    public void AppliesOrientationAndRemovesMetadata(byte orientation, string expectedCorners)
    {
        using var bitmap = new SKBitmap(32, 16);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var paint = new SKPaint { Color = SKColors.Lime };
            canvas.DrawRect(16, 0, 16, 8, paint);
            paint.Color = SKColors.Blue;
            canvas.DrawRect(0, 8, 16, 8, paint);
            paint.Color = SKColors.White;
            canvas.DrawRect(16, 8, 16, 8, paint);
        }

        using var source = SKImage.FromBitmap(bitmap);
        using var encoded = source.Encode(SKEncodedImageFormat.Jpeg, 100);
        var jpeg = encoded.ToArray();
        byte[] exif = [
            0xff, 0xe1, 0, 34, 0x45, 0x78, 0x69, 0x66, 0, 0,
            0x49, 0x49, 42, 0, 8, 0, 0, 0, 1, 0,
            0x12, 1, 3, 0, 1, 0, 0, 0, orientation, 0, 0, 0, 0, 0, 0, 0
        ];
        var input = jpeg[..2].Concat(exif).Concat(jpeg[2..]).ToArray();
        using var inputData = SKData.CreateCopy(input);
        using var inputCodec = SKCodec.Create(inputData);
        Assert.Equal((SKEncodedOrigin)orientation, inputCodec.EncodedOrigin);

        var result = ImageNormalizer.Normalize(input, 512);
        using var output = SKBitmap.Decode(result);
        Assert.Equal(orientation >= 5 ? 16 : 32, output.Width);
        Assert.Equal(orientation >= 5 ? 32 : 16, output.Height);
        Assert.DoesNotContain("Exif", System.Text.Encoding.ASCII.GetString(result));
        var corners = new[] {
            output.GetPixel(output.Width / 4, output.Height / 4),
            output.GetPixel(output.Width * 3 / 4, output.Height / 4),
            output.GetPixel(output.Width / 4, output.Height * 3 / 4),
            output.GetPixel(output.Width * 3 / 4, output.Height * 3 / 4)
        };
        var palette = new Dictionary<char, SKColor> {
            ['A'] = SKColors.Red, ['B'] = SKColors.Lime, ['C'] = SKColors.Blue, ['D'] = SKColors.White
        };
        for (var i = 0; i < corners.Length; i++)
        {
            var expected = palette[expectedCorners[i]];
            Assert.InRange(Math.Abs(corners[i].Red - expected.Red), 0, 20);
            Assert.InRange(Math.Abs(corners[i].Green - expected.Green), 0, 20);
            Assert.InRange(Math.Abs(corners[i].Blue - expected.Blue), 0, 20);
        }
    }

    private static byte[] CreateImage(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.CornflowerBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    private sealed class BlockingStream : Stream
    {
        private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task Started => started.Task;
        public void Unblock() => release.SetResult();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            started.TrySetResult();
            await release.Task.WaitAsync(cancellationToken);
            return 0;
        }
    }
}
