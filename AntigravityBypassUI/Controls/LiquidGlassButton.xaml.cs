namespace AntigravityBypassUI.Controls;

public partial class LiquidGlassButton : ContentView
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(LiquidGlassButton), string.Empty);

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(LiquidGlassButton), null);

    public static readonly BindableProperty IsDangerProperty =
        BindableProperty.Create(nameof(IsDanger), typeof(bool), typeof(LiquidGlassButton), false,
            propertyChanged: (bindable, _, _) => ((LiquidGlassButton)bindable).UpdateAppearance());

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(double), typeof(LiquidGlassButton), 22.0,
            propertyChanged: (bindable, _, newVal) =>
            {
                var ctrl = (LiquidGlassButton)bindable;
                var r = (double)newVal;
                ctrl.OuterBorder.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = r };
                ctrl.GlowOverlay.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = r };
                ctrl.TopSheen.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
                {
                    CornerRadius = new CornerRadius(r, r, 0, 0)
                };
            });

    public static readonly BindableProperty ButtonHeightProperty =
        BindableProperty.Create(nameof(ButtonHeight), typeof(double), typeof(LiquidGlassButton), 44.0,
            propertyChanged: (bindable, _, newVal) =>
            {
                var ctrl = (LiquidGlassButton)bindable;
                var height = (double)newVal;
                ctrl.OuterBorder.HeightRequest = height;
                ctrl.OuterBorder.MinimumHeightRequest = height;
                ctrl.TopSheen.HeightRequest = Math.Clamp(height * 0.42, 10.0, 18.0);
            });

    public static readonly BindableProperty InnerPaddingProperty =
        BindableProperty.Create(nameof(InnerPadding), typeof(Thickness), typeof(LiquidGlassButton), new Thickness(16, 10),
            propertyChanged: (bindable, _, newVal) =>
            {
                var ctrl = (LiquidGlassButton)bindable;
                var p = (Thickness)newVal;
                ctrl.OuterBorder.Padding = p;
                var negative = new Thickness(-p.Left, -p.Top, -p.Right, -p.Bottom);
                ctrl.GlowOverlay.Margin = negative;
                ctrl.TopSheen.Margin = negative;
            });

    public static readonly BindableProperty IconSizeProperty =
        BindableProperty.Create(nameof(IconSize), typeof(double), typeof(LiquidGlassButton), 16.0,
            propertyChanged: (bindable, _, newVal) =>
            {
                var ctrl = (LiquidGlassButton)bindable;
                var size = (double)newVal;
                ctrl.ButtonIcon.WidthRequest = size;
                ctrl.ButtonIcon.HeightRequest = size;
            });

    public static readonly BindableProperty IconSourceProperty =
        BindableProperty.Create(nameof(IconSource), typeof(ImageSource), typeof(LiquidGlassButton), null,
            propertyChanged: (bindable, _, newVal) =>
            {
                var ctrl = (LiquidGlassButton)bindable;
                var img = newVal as ImageSource;
                ctrl.ButtonIcon.Source = img;
                ctrl.ButtonIcon.IsVisible = img is not null;
                ctrl.LabelWithIconPanel.IsVisible = img is null;
            });

    public static readonly BindableProperty LeadingIconSourceProperty =
        BindableProperty.Create(nameof(LeadingIconSource), typeof(ImageSource), typeof(LiquidGlassButton), null,
            propertyChanged: (bindable, _, newVal) =>
            {
                var ctrl = (LiquidGlassButton)bindable;
                var img = newVal as ImageSource;
                ctrl.LeadingIcon.Source = img;
                ctrl.LeadingIcon.IsVisible = img is not null;
            });

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public bool IsDanger
    {
        get => (bool)GetValue(IsDangerProperty);
        set => SetValue(IsDangerProperty, value);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public double ButtonHeight
    {
        get => (double)GetValue(ButtonHeightProperty);
        set => SetValue(ButtonHeightProperty, value);
    }

    public Thickness InnerPadding
    {
        get => (Thickness)GetValue(InnerPaddingProperty);
        set => SetValue(InnerPaddingProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public ImageSource? IconSource
    {
        get => (ImageSource?)GetValue(IconSourceProperty);
        set => SetValue(IconSourceProperty, value);
    }

    public ImageSource? LeadingIconSource
    {
        get => (ImageSource?)GetValue(LeadingIconSourceProperty);
        set => SetValue(LeadingIconSourceProperty, value);
    }

    public event EventHandler? Clicked;

    public LiquidGlassButton()
    {
        InitializeComponent();
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IsEnabled))
            {
                UpdateAppearance();
            }
        };
        UpdateAppearance();
    }

    private void UpdateAppearance()
    {
        Opacity = IsEnabled ? 1.0 : 0.42;

        if (IsDanger)
        {
            OuterBorder.BackgroundColor = Color.FromArgb("#28FB7185");
            ButtonLabel.TextColor = Color.FromArgb("#FFE4E9");
        }
        else
        {
            OuterBorder.BackgroundColor = Color.FromArgb("#1AEBEBEB");
            ButtonLabel.TextColor = Color.FromArgb("#F8FAFC");
        }
    }

    private void OnPointerEntered(object? sender, PointerEventArgs e)
    {
        if (!IsEnabled) return;
        UpdateGlowCenter(e);
        GlowOverlay.FadeTo(1.0, 140, Easing.CubicOut);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!IsEnabled) return;
        UpdateGlowCenter(e);
    }

    private void OnPointerExited(object? sender, PointerEventArgs e)
    {
        GlowOverlay.FadeTo(0.0, 200, Easing.CubicIn);
    }

    private void UpdateGlowCenter(PointerEventArgs e)
    {
        var pos = e.GetPosition(OuterBorder);
        if (pos is null || OuterBorder.Width <= 0 || OuterBorder.Height <= 0)
            return;

        var nx = Math.Clamp(pos.Value.X / OuterBorder.Width, 0.0, 1.0);
        var ny = Math.Clamp(pos.Value.Y / OuterBorder.Height, 0.0, 1.0);
        GlowBrush.Center = new Point(nx, ny);
    }

    private async void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!IsEnabled) return;

        await OuterBorder.ScaleTo(0.96, 65, Easing.CubicOut);
        await OuterBorder.ScaleTo(1.0, 90, Easing.CubicIn);
        Clicked?.Invoke(this, EventArgs.Empty);
    }
}
