namespace Litra.Mobile.Graphics;

/// <summary>La lettura in litri resta separata dall'oscillazione decorativa delle onde.</summary>
internal sealed class FuelTankDrawable : IDrawable
{
    public double Level { get; set; }
    public double Phase { get; set; }

    private static readonly Color Edge = Color.FromArgb("#634451");
    private static readonly Color Ticks = Color.FromArgb("#61463241");
    private static readonly Color Highlight = Color.FromArgb("#AEFFFFFF");
    private static readonly Color BackWave = Color.FromArgb("#B3EFDB");
    private static readonly LinearGradientPaint Steel = new(
        [
            new(0, Color.FromArgb("#B8AAAE")),
            new(.18f, Color.FromArgb("#FAF9FA")),
            new(.4f, Color.FromArgb("#C9C1C3")),
            new(.64f, Color.FromArgb("#F5F1F1")),
            new(1, Color.FromArgb("#8F777E"))
        ], new(0, 0), new(.8, 1));
    private static readonly LinearGradientPaint Liquid = new(
        [new(0, Color.FromArgb("#92E4BA")), new(1, Color.FromArgb("#72D6A9"))],
        new(0, 0), new(0, 1));
    private static readonly LinearGradientPaint Glass = new(
        [new(0, Color.FromArgb("#E9E8ED")), new(.42f, Colors.White), new(1, Color.FromArgb("#E9E8ED"))],
        new(0, 0), new(0, 1));
    private static readonly LinearGradientPaint Reflection = new(
        [
            new(0, Color.FromArgb("#25644553")),
            new(.04f, Color.FromArgb("#34FFFFFF")),
            new(.13f, Color.FromArgb("#00FFFFFF")),
            new(.87f, Color.FromArgb("#00FFFFFF")),
            new(.96f, Color.FromArgb("#34FFFFFF")),
            new(1, Color.FromArgb("#25644553"))
        ], new(0, 0), new(1, 0));

    // Disegno in uno spazio di riferimento 400 x 232, adattato al dispositivo.
    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        if (dirtyRect.Width <= 0 || dirtyRect.Height <= 0) return;
        canvas.SaveState();
        canvas.Antialias = true;
        canvas.Scale(dirtyRect.Width / 400, dirtyRect.Height / 232);
        canvas.StrokeColor = Edge;
        canvas.StrokeSize = 1.8f;
        canvas.SetFillPaint(Steel, new RectF(58, 205, 34, 23));
        canvas.FillRoundedRectangle(58, 196, 34, 32, 4);
        canvas.DrawRoundedRectangle(58, 196, 34, 32, 4);
        canvas.SetFillPaint(Steel, new RectF(308, 205, 34, 23));
        canvas.FillRoundedRectangle(308, 196, 34, 32, 4);
        canvas.DrawRoundedRectangle(308, 196, 34, 32, 4);
        canvas.SetFillPaint(Steel, new RectF(180, 10, 40, 16));
        canvas.FillRectangle(180, 10, 40, 16);
        canvas.DrawRectangle(180, 10, 40, 16);
        canvas.FillColor = Edge;
        canvas.FillRoundedRectangle(172, 2, 56, 13, 4);
        canvas.StrokeColor = Highlight;
        for (int x = 178; x < 226; x += 6)
            canvas.DrawLine(x, 4, x, 12);

        using var outer = Body(2, 23, 396, 190);
        canvas.SetFillPaint(Steel, new RectF(2, 23, 396, 190));
        canvas.FillPath(outer);
        canvas.StrokeSize = 2.4f;
        canvas.StrokeColor = Edge;
        canvas.DrawPath(outer);

        using var inner = Body(10, 31, 380, 174);
        canvas.SaveState();
        canvas.ClipPath(inner);
        var area = new RectF(10, 31, 380, 174);
        canvas.SetFillPaint(Glass, area);
        canvas.FillRectangle(10, 31, 380, 174);

        double fraction = Math.Clamp(Level, 0, 1);
        float surface = 205f - (float)fraction * 174f;
        float amplitude = MathF.Min(4.4f, MathF.Min(surface - 31, 205 - surface) * .55f);
        if (fraction > 0)
        {
            canvas.FillColor = BackWave;
            FillWave(canvas, surface - amplitude * .55f, amplitude * .85f, 1.35 - Phase);
            canvas.SetFillPaint(Liquid, new RectF(10, surface, 380, Math.Max(1f, 205f - surface)));
            FillWave(canvas, surface, amplitude, Phase);
        }

        canvas.SetFillPaint(Reflection, area);
        canvas.FillRectangle(10, 31, 380, 174);
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = Ticks;
        canvas.StrokeSize = 1.8f;
        for (int i = -4; i <= 4; i++)
        {
            int y = 118 + 13 * i;
            int tick = i % 4 == 0 ? 13 : 7;
            canvas.DrawLine(38, y, 38 + tick, y);
            canvas.DrawLine(362, y, 362 - tick, y);
        }
        canvas.StrokeColor = Highlight;
        canvas.StrokeSize = 6;
        canvas.DrawLine(79, 45, 145, 45);
        canvas.RestoreState();
        canvas.RestoreState();
    }

    private static PathF Body(float x, float y, float width, float height)
    {
        var path = new PathF();
        const float radius = 68;
        float right = x + width;
        float bottom = y + height;
        float middle = y + height / 2;
        path.MoveTo(x + radius, y);
        path.LineTo(right - radius, y);
        path.CurveTo(right - 22, y, right, y + 34, right, middle);
        path.CurveTo(right, bottom - 34, right - 22, bottom, right - radius, bottom);
        path.LineTo(x + radius, bottom);
        path.CurveTo(x + 22, bottom, x, bottom - 34, x, middle);
        path.CurveTo(x, y + 34, x + 22, y, x + radius, y);
        path.Close();
        return path;
    }

    private static void FillWave(ICanvas canvas, float surface, float amplitude, double phase)
    {
        using var path = new PathF();
        path.MoveTo(10, 206);
        for (int x = 10; x <= 390; x += 4)
        {
            double angle = (x - 10) * Math.Tau / 190 + phase;
            path.LineTo(x, surface + amplitude * (float)Math.Sin(angle));
        }
        path.LineTo(390, 206);
        path.Close();
        canvas.FillPath(path);
    }
}
