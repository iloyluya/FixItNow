using System.Security.Cryptography;
using SkiaSharp;

namespace FixItNow;

public sealed class Uploads(string root)
{
    public string PathFor(string name) => Path.Combine(root, name);

    public async Task<UploadedImage> Store(IFormFile file, CancellationToken ct)
    {
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var png = extension == ".png";
        if ((!png && extension is not (".jpg" or ".jpeg")) ||
            file.ContentType != (png ? "image/png" : "image/jpeg") ||
            file.Length is < 10 or > 5_242_880)
            throw new InvalidDataException("5 MB altında PNG veya JPEG yükleyin.");
        await using var source = file.OpenReadStream();
        var signature = new byte[8];
        await source.ReadExactlyAsync(signature, ct);
        if (png ? !signature.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) :
            signature[0] != 255 || signature[1] != 216 || signature[2] != 255)
            throw new InvalidDataException("Fotoğrafın dosya imzası geçersiz.");
        source.Position = 0;
        var name = Guid.NewGuid().ToString("N") + (png ? ".png" : ".jpg");
        try
        {
            using var stream = new SKManagedStream(source, false);
            using var codec = SKCodec.Create(stream);
            if (codec is null || codec.FrameCount > 1 || (long)codec.Info.Width * codec.Info.Height > 16_000_000 ||
                codec.EncodedFormat != (png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg))
                throw new InvalidDataException("Fotoğraf okunamadı veya boyutları çok büyük.");
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var bitmap = new SKBitmap(info);
            if (codec.GetPixels(info, bitmap.GetPixels()) != SKCodecResult.Success)
                throw new InvalidDataException("Fotoğraf eksik veya bozuk.");
            using var oriented = Orient(bitmap, codec.EncodedOrigin);
            var scale = Math.Min(1d, 1600d / Math.Max(oriented.Width, oriented.Height));
            var sampling = new SKSamplingOptions(SKFilterMode.Linear);
            using var resized = oriented.Resize(new SKImageInfo(Math.Max(1, (int)(oriented.Width * scale)),
                Math.Max(1, (int)(oriented.Height * scale))), sampling);
            using var encoded = resized.Encode(png ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg, 88);
            if (encoded is null) throw new InvalidDataException("Fotoğraf dönüştürülemedi.");
            await using (var target = new FileStream(PathFor(name), FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 64 * 1024, useAsync: true))
            {
                using var sanitized = encoded.AsStream();
                await sanitized.CopyToAsync(target, ct);
            }
            await using var output = new FileStream(PathFor(name), FileMode.Open, FileAccess.Read,
                FileShare.Read, 64 * 1024, useAsync: true);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(output, ct));
            return new UploadedImage { FileName = name, Hash = hash, Bytes = output.Length };
        }
        catch { File.Delete(PathFor(name)); throw; }
    }

    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var swap = (int)origin >= 5;
        var output = new SKBitmap(swap ? source.Height : source.Width, swap ? source.Width : source.Height);
        var w = source.Width;
        var h = source.Height;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity
        };
        using var canvas = new SKCanvas(output);
        canvas.SetMatrix(matrix);
        canvas.DrawBitmap(source, 0, 0);
        return output;
    }

    public async Task<bool> Verify(UploadedImage image, CancellationToken ct)
    {
        if (!File.Exists(PathFor(image.FileName))) return false;
        await using var file = new FileStream(PathFor(image.FileName), FileMode.Open, FileAccess.Read,
            FileShare.Read, 64 * 1024, useAsync: true);
        return Convert.ToHexString(await SHA256.HashDataAsync(file, ct)) == image.Hash;
    }
}
