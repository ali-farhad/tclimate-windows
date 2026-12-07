using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;

internal static class CardArtwork
{
    internal const int Width = 600;
    internal const int HeroHeight = 224;
    private static readonly string AlpinePath = Path.Combine(AppContext.BaseDirectory, "Assets", "Alpine.jpg");
    private static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(codec => codec.FormatID == ImageFormat.Jpeg.Guid);

    internal static string Hero(int setpoint, bool running, int mode)
    {
        using var bitmap = new Bitmap(Width, HeroHeight);
        using var graphics = Graphics.FromImage(bitmap);
        Prepare(graphics);
        var bounds = new Rectangle(0, 0, Width, HeroHeight);
        using var frame = Rounded(bounds, 24);
        graphics.SetClip(frame);
        graphics.Clear(Color.FromArgb(10, 28, 45));
        using (var alpine = Image.FromFile(AlpinePath))
        {
            graphics.DrawImage(alpine, bounds);
        }
        using (var veil = new LinearGradientBrush(bounds, Color.FromArgb(24, 6, 29, 52), Color.FromArgb(192, 5, 15, 30), 90f))
        {
            graphics.FillRectangle(veil, bounds);
        }

        var accent = running ? mode switch
        {
            4 => Color.FromArgb(255, 189, 135),
            2 => Color.FromArgb(166, 211, 237),
            3 => Color.FromArgb(167, 236, 214),
            _ => Color.FromArgb(137, 225, 255),
        } : Color.FromArgb(155, 175, 188);

        using (var shadow = new SolidBrush(Color.FromArgb(126, 0, 9, 24)))
        using (var outline = Rounded(new Rectangle(54, 65, 492, 130), 34))
        {
            graphics.FillPath(shadow, outline);
        }
        var shell = new Rectangle(48, 51, 504, 130);
        Gradient(graphics, shell, 34, Color.FromArgb(249, 253, 255), Color.FromArgb(139, 165, 185));
        Fill(graphics, new Rectangle(52, 57, 496, 77), 27, Color.FromArgb(75, 255, 255, 255));

        var vent = new Rectangle(67, 144, 466, 25);
        Gradient(graphics, vent, 9, Color.FromArgb(19, 37, 53), Color.FromArgb(43, 68, 86));
        using (var vane = new Pen(Color.FromArgb(96, 128, 150), 1.4f))
        {
            graphics.DrawLine(vane, 75, 153, 525, 153);
            graphics.DrawLine(vane, 79, 159, 521, 159);
        }

        Fill(graphics, new Rectangle(361, 70, 165, 62), 14, Color.FromArgb(206, 223, 235));
        Gradient(graphics, new Rectangle(365, 73, 157, 55), 12, Color.FromArgb(5, 21, 35), Color.FromArgb(17, 42, 58));
        DrawLabel(graphics, "SET", new Rectangle(374, 79, 39, 42), 11, Color.FromArgb(196, 218, 231), true);
        DrawLabel(graphics, setpoint >= 0 ? setpoint.ToString(CultureInfo.CurrentCulture) + "°" : "—",
            new Rectangle(408, 77, 78, 46), 37, accent, true);
        DrawLabel(graphics, "C", new Rectangle(485, 88, 26, 30), 16, accent, true);

        Snowflake(graphics, 96, 101, Color.FromArgb(53, 87, 115));
        Fill(graphics, new Rectangle(122, 97, 9, 9), 5, running ? accent : Color.FromArgb(109, 133, 150));

        if (running)
        {
            using var airflow = new Pen(Color.FromArgb(126, accent), 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            foreach (var x in new[] { 260, 300, 340 })
                graphics.DrawBezier(airflow, x, 181, x - 1, 192, x - 14, 194, x - 17, 207);
        }

        return Encode(bitmap);
    }

    internal static string Usage((DateOnly Date, double? Kwh)[] days)
    {
        const int chartHeight = 234;
        using var bitmap = new Bitmap(Width, chartHeight);
        using var graphics = Graphics.FromImage(bitmap);
        Prepare(graphics);
        var bounds = new Rectangle(0, 0, Width, chartHeight);
        Gradient(graphics, bounds, 22, Color.FromArgb(26, 48, 72), Color.FromArgb(9, 21, 37));
        using var rule = new Pen(Color.FromArgb(77, 105, 128), 1);
        foreach (var y in new[] { 56, 109, 162 }) graphics.DrawLine(rule, 23, y, 577, y);

        var max = Math.Max(1, days.Select(day => day.Kwh ?? 0).Max());
        for (var i = 0; i < days.Length; i++)
        {
            var day = days[i];
            var x = 26 + i * 79;
            if (day.Kwh is double kwh)
            {
                var height = Math.Max(4, (int)(kwh / max * 102));
                Gradient(graphics, new Rectangle(x + 17, 162 - height, 42, height), Math.Min(7, height / 2),
                    i == days.Length - 1 ? Color.FromArgb(166, 239, 255) : Color.FromArgb(101, 186, 230),
                    Color.FromArgb(46, 101, 154));
            }
            DrawLabel(graphics, day.Kwh is double value ? value.ToString("0.#", CultureInfo.CurrentCulture) : "—",
                new Rectangle(x, 170, 76, 25), 18, Color.FromArgb(235, 246, 255), true);
            DrawLabel(graphics, day.Date.ToString("ddd", CultureInfo.CurrentCulture), new Rectangle(x, 197, 76, 25),
                15, Color.FromArgb(174, 201, 221));
        }

        return Encode(bitmap);
    }

    private static void Prepare(Graphics graphics)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    private static GraphicsPath Rounded(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        if (radius < 2)
        {
            path.AddRectangle(bounds);
            return path;
        }

        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    private static void Fill(Graphics graphics, Rectangle bounds, int radius, Color color)
    {
        using var path = Rounded(bounds, radius);
        using var brush = new SolidBrush(color);
        graphics.FillPath(brush, path);
    }

    private static void Gradient(Graphics graphics, Rectangle bounds, int radius, Color top, Color bottom)
    {
        using var path = Rounded(bounds, radius);
        using var brush = new LinearGradientBrush(bounds, top, bottom, 90f);
        graphics.FillPath(brush, path);
    }

    private static void DrawLabel(Graphics graphics, string label, Rectangle bounds, int size, Color color, bool strong = false)
    {
        using var font = new Font("Segoe UI", size, strong ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        graphics.DrawString(label, font, brush, bounds, format);
    }

    private static void Snowflake(Graphics graphics, float x, float y, Color color)
    {
        using var pen = new Pen(color, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        var state = graphics.Save();
        graphics.TranslateTransform(x, y);
        for (var spoke = 0; spoke < 6; spoke++)
        {
            graphics.DrawLine(pen, 0, 0, 0, -15);
            graphics.DrawLines(pen, [new PointF(-5, -13), new PointF(0, -8), new PointF(5, -13)]);
            graphics.RotateTransform(60);
        }
        graphics.Restore(state);
    }

    private static string Encode(Bitmap bitmap)
    {
        using var image = new MemoryStream();
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(Encoder.Quality, 75L);
        bitmap.Save(image, Jpeg, parameters);
        return "data:image/jpeg;base64," + Convert.ToBase64String(image.GetBuffer(), 0, (int)image.Length);
    }
}
