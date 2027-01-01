using NetWatchr.Core.Driving;
using NetWatchr.Core.Games;
using SkiaSharp;

namespace NetWatchr.Platform.Tests;

/// <summary>Real pictures on a real sheet, and how many runs are kept.</summary>
public sealed class DrivePicturesTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "NetWatchr.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Picture(string name, SKColor color)
    {
        string path = Path.Combine(Directory.CreateDirectory(Path.Combine(_folder, "shots", "player1")).FullName, name);
        using SKBitmap bitmap = new(640, 360);
        bitmap.Erase(color);
        using FileStream file = File.Create(path);
        bitmap.Encode(file, SKEncodedImageFormat.Png, 100);
        return path;
    }

    [Fact]
    public void EveryPictureIsOnTheSheetWhereItBelongsWithItsLabel()
    {
        string red = Picture("a.png", SKColors.Red);
        string blue = Picture("b.png", SKColors.Blue);
        string path = Path.Combine(_folder, "sheet.png");
        new DrivePictures().WriteSheet([new DrivePicture(red, "1  red"), new DrivePicture(blue, "2  blue")], path);

        using SKBitmap sheet = SKBitmap.Decode(path);
        ContactSheet layout = ContactSheet.Arrange([(640, 360), (640, 360)]);
        (sheet.Width, sheet.Height).Should().Be((layout.Width, layout.Height));
        SKColor Middle(SheetPlace place) => sheet.GetPixel(place.X + place.Width / 2, place.Y + place.Height / 2);
        Middle(layout.Places[0]).Should().Be(SKColors.Red);
        Middle(layout.Places[1]).Should().Be(SKColors.Blue);
        SheetPlace first = layout.Places[0];
        Enumerable.Range(first.X, 100).SelectMany(x => Enumerable.Range(first.Y + first.Height + 1, ContactSheet.LabelHeight - 2).Select(y => sheet.GetPixel(x, y)))
            .Should().Contain(color => color.Red > 0xC0, "the label is written there");
    }

    [Fact]
    public void APictureStillBeingWrittenIsLeftForLater()
    {
        string whole = Picture("a.png", SKColors.Red);
        byte[] bytes = File.ReadAllBytes(whole);
        File.WriteAllBytes(Path.Combine(_folder, "shots", "player1", "b.png"), bytes[..^20]);
        new DrivePictures().Finished(Path.Combine(_folder, "shots")).Should().Equal(whole);
        new DrivePictures().Finished(Path.Combine(_folder, "nowhere")).Should().BeEmpty();
    }

    /// <summary><b>What breaks if this fails:</b> driven runs fill the disk, or push out the playtests somebody played.</summary>
    [Fact]
    public void OnlyTheOldestDrivenRunsGo()
    {
        List<string> runs = Enumerable.Range(1, 22).Select(day => $"2026-12-{day:00}_10-00-00-drive").ToList();
        string[] others = ["2026-11-01_10-00-00", "2026-11-01_10-00-00-net", "mine-drive"];
        foreach (string name in runs.Concat(others))
            Directory.CreateDirectory(Path.Combine(_folder, name));
        PlaytestCleanup.PruneDrives(_folder);
        Directory.GetDirectories(_folder).Select(Path.GetFileName).Should().BeEquivalentTo(runs.Skip(22 - PlayRules.SessionsKept + 1).Concat(others));
    }
}
