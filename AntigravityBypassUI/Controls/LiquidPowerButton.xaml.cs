namespace AntigravityBypassUI.Controls;

public partial class LiquidPowerButton : ContentView
{
    public static readonly BindableProperty IsActiveProperty =
        BindableProperty.Create(nameof(IsActive), typeof(bool), typeof(LiquidPowerButton), false,
            propertyChanged: (bindable, _, _) => ((LiquidPowerButton)bindable).UpdateStateAnimated());

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(LiquidPowerButton), "ЗАПУСТИТЬ");

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public event EventHandler? Clicked;

    public LiquidPowerButton()
    {
        InitializeComponent();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsEnabled))
            {
                Opacity = IsEnabled ? 1.0 : 0.45;
            }
        };
    }

    private void UpdateStateAnimated()
    {
        if (IsActive)
        {
            PowerCircle.BackgroundColor = Color.FromArgb("#28EF4444");
            PowerCircle.Stroke = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb("#EEFCA5A5"), 0.0f),
                    new GradientStop(Color.FromArgb("#55EF4444"), 0.5f),
                    new GradientStop(Color.FromArgb("#BBFCA5A5"), 1.0f)
                },
                new Point(0, 0),
                new Point(1, 1));

            CircleShadow.Brush = new SolidColorBrush(Color.FromArgb("#CCEF4444"));
            CircleShadow.Radius = 14;
            CircleShadow.Opacity = 0.75f;

            _ = RedBlurAura.FadeTo(0.88, 260, Easing.CubicOut);
            _ = InnerRedGlow.FadeTo(1.0, 260, Easing.CubicOut);
        }
        else
        {
            PowerCircle.BackgroundColor = Color.FromArgb("#1AEBEBEB");
            PowerCircle.Stroke = new LinearGradientBrush(
                new GradientStopCollection
                {
                    new GradientStop(Color.FromArgb("#D8F0F0F0"), 0.0f),
                    new GradientStop(Color.FromArgb("#30FFFFFF"), 0.5f),
                    new GradientStop(Color.FromArgb("#88F0F0F0"), 1.0f)
                },
                new Point(0, 0),
                new Point(1, 1));

            CircleShadow.Brush = new SolidColorBrush(Color.FromArgb("#66000000"));
            CircleShadow.Radius = 10;
            CircleShadow.Opacity = 0.45f;

            _ = RedBlurAura.FadeTo(0.0, 220, Easing.CubicIn);
            _ = InnerRedGlow.FadeTo(0.0, 220, Easing.CubicIn);
        }
    }

    private void OnPointerEntered(object? sender, PointerEventArgs e)
    {
        if (!IsEnabled) return;
        UpdateHoverCenter(e);
        HoverGlow.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!IsEnabled) return;
        UpdateHoverCenter(e);
    }

    private void OnPointerExited(object? sender, PointerEventArgs e)
    {
        HoverGlow.FadeTo(0.0, 180, Easing.CubicIn);
    }

    private void UpdateHoverCenter(PointerEventArgs e)
    {
        var pos = e.GetPosition(PowerCircle);
        if (pos is null || PowerCircle.Width <= 0 || PowerCircle.Height <= 0)
            return;

        var nx = Math.Clamp(pos.Value.X / PowerCircle.Width, 0.0, 1.0);
        var ny = Math.Clamp(pos.Value.Y / PowerCircle.Height, 0.0, 1.0);
        HoverGlowBrush.Center = new Point(nx, ny);
    }

    private async void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!IsEnabled) return;

        await PowerCircle.ScaleTo(0.94, 70, Easing.CubicOut);
        await PowerCircle.ScaleTo(1.0, 100, Easing.CubicIn);
        Clicked?.Invoke(this, EventArgs.Empty);
    }
}
