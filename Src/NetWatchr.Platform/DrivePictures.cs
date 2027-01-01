using NetWatchr.Core.Driving;
using SkiaSharp;

namespace NetWatchr.Platform;

/// <summary>Finds the pictures a driven game saves, and draws them on one sheet.</summary>
public sealed class DrivePictures : IDrivePictures
{
    private const float LabelSize = 20;

    /// <summary>A PNG's last chunk: a picture without it is still being written.</summary>
    private static ReadOnlySpan<byte> End => "IEND"u8;

    private const int EndLength = 12;

    public IReadOnlyList<string> Finished(string folder) =>
        Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.png", SearchOption.AllDirectories).Where(IsFinished).Order(StringComparer.Ordinal).ToList()
            : [];

    private static bool IsFinished(string path)
    {
        try
        {
            using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length < EndLength)
                return false;
            Span<byte> last = stackalloc byte[EndLength];
            file.Seek(-EndLength, SeekOrigin.End);
            file.ReadExactly(last);
            return last.IndexOf(End) >= 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void WriteSheet(IReadOnlyList<DrivePicture> pictures, string path)
    {
        List<SKImage> images = [];
        try
        {
            foreach (DrivePicture picture in pictures)
                images.Add(SKImage.FromEncodedData(picture.Path) ?? throw new InvalidDataException("Not a picture: " + picture.Path));
            ContactSheet sheet = ContactSheet.Arrange(images.Select(each => (each.Width, each.Height)).ToList());
            using SKSurface surface = SKSurface.Create(new SKImageInfo(sheet.Width, sheet.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
            using SKFont font = new(SKTypeface.Default, LabelSize);
            using SKPaint ink = new() { Color = new SKColor(0xE6, 0xE6, 0xE6), IsAntialias = true };
            surface.Canvas.Clear(new SKColor(0x1A, 0x1A, 0x1A));
            for (int at = 0; at < images.Count; at++)
            {
                SheetPlace place = sheet.Places[at];
                surface.Canvas.DrawImage(images[at], SKRect.Create(place.X, place.Y, place.Width, place.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                surface.Canvas.DrawText(pictures[at].Label, place.X, place.Y + place.Height + LabelSize + 4, SKTextAlign.Left, font, ink);
            }
            using SKImage drawn = surface.Snapshot();
            using SKData data = drawn.Encode(SKEncodedImageFormat.Png, 100);
            using FileStream file = File.Create(path);
            data.SaveTo(file);
        }
        finally
        {
            images.ForEach(each => each.Dispose());
        }
    }
}
