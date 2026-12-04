namespace Shiyi;

internal static class WindowSizing
{
    public static Rectangle Fit(Size size, Point location, Rectangle workingArea, int margin)
    {
        int inset = Math.Min(margin, Math.Max(0, Math.Min(workingArea.Width, workingArea.Height) / 8));
        var area = Rectangle.Inflate(workingArea, -inset, -inset);
        int width = Math.Clamp(size.Width, 1, area.Width), height = Math.Clamp(size.Height, 1, area.Height);
        return new Rectangle(Math.Clamp(location.X, area.Left, area.Right - width),
            Math.Clamp(location.Y, area.Top, area.Bottom - height), width, height);
    }
}
