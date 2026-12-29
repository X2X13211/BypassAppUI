namespace AntigravityBypassUI.Services;

public sealed record GlassThemePalette(
    string Name,
    Color Swatch,
    Color CanvasBase,
    Color CanvasMid,
    Color CanvasDeep,
    Color Orb1Start,
    Color Orb1Mid,
    Color Orb2Start,
    Color Orb2Mid,
    Color Orb3Start,
    Color Orb3Mid);

public sealed class ThemeManager
{
    private static readonly GlassThemePalette[] Palettes =
    [
        new(
            "Графит",
            Color.FromArgb("#8E9BAE"),
            Color.FromArgb("#0A0C10"),
            Color.FromArgb("#101319"),
            Color.FromArgb("#151922"),
            Color.FromArgb("#884B5568"),
            Color.FromArgb("#442E3646"),
            Color.FromArgb("#77394252"),
            Color.FromArgb("#44232A36"),
            Color.FromArgb("#66343C4A"),
            Color.FromArgb("#33202632")),
        new(
            "Океан",
            Color.FromArgb("#84B5CD"),
            Color.FromArgb("#0C192C"),
            Color.FromArgb("#142947"),
            Color.FromArgb("#1B365C"),
            Color.FromArgb("#CC84B5CD"),
            Color.FromArgb("#884A78A8"),
            Color.FromArgb("#CC395071"),
            Color.FromArgb("#AA2A466B"),
            Color.FromArgb("#BB355078"),
            Color.FromArgb("#88253A5C"))
    ];

    public static int PaletteCount => Palettes.Length;

    public static int ClampIndex(int index) => Math.Clamp(index, 0, Palettes.Length - 1);

    public static void ApplyTheme(
        int index,
        bool animate,
        View themeToggleThumbContainer,
        VisualElement themeActiveGlow,
        Microsoft.Maui.Controls.Shapes.Ellipse themeToggleThumb,
        Border themeToggleTrack,
        BoxView canvasBackgroundBox,
        Microsoft.Maui.Controls.Shapes.Ellipse orbTopRight,
        Microsoft.Maui.Controls.Shapes.Ellipse orbLeftMid,
        Microsoft.Maui.Controls.Shapes.Ellipse orbBottomRight,
        params Border[] modalCards)
    {
        var palette = Palettes[ClampIndex(index)];
        var isOcean = index == 1;

        if (animate)
        {
            _ = themeToggleThumbContainer.TranslateTo(isOcean ? 23 : 0, 0, 200, Easing.CubicOut);
            _ = themeActiveGlow.FadeTo(isOcean ? 1.0 : 0.0, 220, Easing.CubicOut);
        }
        else
        {
            themeToggleThumbContainer.TranslationX = isOcean ? 23 : 0;
            themeActiveGlow.Opacity = isOcean ? 1.0 : 0.0;
        }

        themeToggleThumb.Fill = new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb("#FFFFFFFF"), 0.0f),
                new GradientStop(isOcean ? Color.FromArgb("#E8F4FF") : Color.FromArgb("#D8E2F0"), 0.65f),
                new GradientStop(isOcean ? Color.FromArgb("#B8D8EE") : Color.FromArgb("#9EB0C8"), 1.0f)
            ],
            new Point(0.35, 0.3),
            0.7);

        themeToggleTrack.Stroke = new LinearGradientBrush(
            [
                new GradientStop(isOcean ? Color.FromArgb("#EEB8DCF2") : Color.FromArgb("#D8F0F0F0"), 0.0f),
                new GradientStop(isOcean ? Color.FromArgb("#5584B5CD") : Color.FromArgb("#30FFFFFF"), 0.5f),
                new GradientStop(isOcean ? Color.FromArgb("#BB84B5CD") : Color.FromArgb("#88F0F0F0"), 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        themeToggleTrack.BackgroundColor = isOcean
            ? Color.FromArgb("#266098C8")
            : Color.FromArgb("#1AEBEBEB");

        canvasBackgroundBox.Background = new LinearGradientBrush(
            [
                new GradientStop(palette.CanvasBase, 0.0f),
                new GradientStop(palette.CanvasMid, 0.55f),
                new GradientStop(palette.CanvasDeep, 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        orbTopRight.Fill = CreateOrbBrush(palette.Orb1Start, palette.Orb1Mid, 0.55f);
        orbLeftMid.Fill = CreateOrbBrush(palette.Orb2Start, palette.Orb2Mid, 0.5f);
        orbBottomRight.Fill = CreateOrbBrush(palette.Orb3Start, palette.Orb3Mid, 0.55f);

        var modalBg = isOcean ? Color.FromArgb("#CC1D385C") : Color.FromArgb("#D6121418");
        var modalStroke = new LinearGradientBrush(
            [
                new GradientStop(isOcean ? Color.FromArgb("#CC84B5CD") : Color.FromArgb("#99FFFFFF"), 0.0f),
                new GradientStop(isOcean ? Color.FromArgb("#4484B5CD") : Color.FromArgb("#26FFFFFF"), 0.5f),
                new GradientStop(isOcean ? Color.FromArgb("#8884B5CD") : Color.FromArgb("#66FFFFFF"), 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        foreach (var card in modalCards)
        {
            card.BackgroundColor = modalBg;
            card.Stroke = modalStroke;
        }
    }

    public static void SetGreenToggle(
        Border track,
        Border activeGlow,
        Microsoft.Maui.Controls.Shapes.Ellipse thumb,
        bool on,
        bool animate)
    {
        if (animate)
        {
            _ = thumb.TranslateTo(on ? 20 : 0, 0, 190, Easing.CubicOut);
            _ = activeGlow.FadeTo(on ? 1.0 : 0.0, 210, Easing.CubicOut);
        }
        else
        {
            thumb.TranslationX = on ? 20 : 0;
            activeGlow.Opacity = on ? 1.0 : 0.0;
        }

        thumb.Fill = new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb("#FFFFFFFF"), 0.0f),
                new GradientStop(on ? Color.FromArgb("#ECFDF5") : Color.FromArgb("#D8E2F0"), 0.65f),
                new GradientStop(on ? Color.FromArgb("#BBF7D0") : Color.FromArgb("#9EB0C8"), 1.0f)
            ],
            new Point(0.35, 0.3),
            0.7);

        track.Stroke = new LinearGradientBrush(
            [
                new GradientStop(on ? Color.FromArgb("#EE86EFAC") : Color.FromArgb("#D8F0F0F0"), 0.0f),
                new GradientStop(on ? Color.FromArgb("#5522C55E") : Color.FromArgb("#30FFFFFF"), 0.5f),
                new GradientStop(on ? Color.FromArgb("#BB4ADE80") : Color.FromArgb("#88F0F0F0"), 1.0f)
            ],
            new Point(0, 0),
            new Point(1, 1));

        track.BackgroundColor = on
            ? Color.FromArgb("#2822C55E")
            : Color.FromArgb("#1AEBEBEB");
    }

    public static void UpdateHoverBrushCenter(VisualElement target, RadialGradientBrush brush, PointerEventArgs e)
    {
        var pos = e.GetPosition(target);
        if (pos is null || target.Width <= 0 || target.Height <= 0)
            return;

        brush.Center = new Point(
            Math.Clamp(pos.Value.X / target.Width, 0.0, 1.0),
            Math.Clamp(pos.Value.Y / target.Height, 0.0, 1.0));
    }

    public static Color GetResourceColor(string key, Color fallback)
    {
        if (Application.Current?.Resources is { } res
            && res.TryGetValue(key, out var raw)
            && raw is Color color)
        {
            return color;
        }

        return fallback;
    }

    private static RadialGradientBrush CreateOrbBrush(Color start, Color mid, float midOffset) =>
        new(
            [
                new GradientStop(start, 0.0f),
                new GradientStop(mid, midOffset),
                new GradientStop(Colors.Transparent, 1.0f)
            ],
            new Point(0.5, 0.5),
            0.5);
}
