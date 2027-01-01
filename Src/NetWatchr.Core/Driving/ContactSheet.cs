namespace NetWatchr.Core.Driving;

/// <summary>A picture on the sheet: its file and what is written under it.</summary>
public sealed record DrivePicture(string Path, string Label);

/// <summary>Where one picture goes, in pixels; its label is right under it.</summary>
public sealed record SheetPlace(int X, int Y, int Width, int Height);

/// <summary>Where every picture goes on one sheet: in rows, in order, never larger than it is.</summary>
public sealed record ContactSheet(int Width, int Height, IReadOnlyList<SheetPlace> Places)
{
    public const int MostWidth = 2400;
    public const int Gap = 12;
    public const int LabelHeight = 34;

    public static ContactSheet Arrange(IReadOnlyList<(int Width, int Height)> pictures)
    {
        int columns = pictures.Count switch { <= 1 => 1, <= 4 => 2, <= 9 => 3, _ => 4 };
        int cell = Math.Min((MostWidth - (columns + 1) * Gap) / columns, pictures.Count == 0 ? 0 : pictures.Max(each => each.Width));
        List<SheetPlace> places = [];
        int top = Gap;
        foreach ((int Width, int Height)[] row in pictures.Chunk(columns))
        {
            int tallest = 0;
            for (int column = 0; column < row.Length; column++)
            {
                int width = Math.Min(cell, row[column].Width);
                int height = (int)Math.Round(row[column].Height * (double)width / row[column].Width);
                places.Add(new SheetPlace(Gap + column * (cell + Gap), top, width, height));
                tallest = Math.Max(tallest, height);
            }
            top += tallest + LabelHeight + Gap;
        }
        return new ContactSheet(columns * (cell + Gap) + Gap, top, places);
    }
}
