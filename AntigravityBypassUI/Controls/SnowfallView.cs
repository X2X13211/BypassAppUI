using System.Diagnostics;

namespace AntigravityBypassUI.Controls;

public sealed class SnowfallView : GraphicsView
{
    private readonly SnowfallDrawable _drawable = new();
    private IDispatcherTimer? _timer;
    private readonly Stopwatch _clock = new();
    private double _lastSeconds;

    public SnowfallView()
    {
        Drawable = _drawable;
        InputTransparent = true;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        Start();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        Stop();
    }

    public void Start()
    {
        if (_timer is not null)
            return;

        _clock.Restart();
        _lastSeconds = 0;

        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(33); // ~30 FPS for low RAM/CPU churn
        _timer.IsRepeating = true;
        _timer.Tick += OnTick;
        _timer.Start();
    }

    public void Stop()
    {
        if (_timer is null)
            return;

        _timer.Stop();
        _timer.Tick -= OnTick;
        _timer = null;
        _clock.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastSeconds, 0.001, 0.05);
        _lastSeconds = now;

        _drawable.Step((float)dt, (float)now);
        Invalidate();
    }

    private sealed class SnowfallDrawable : IDrawable
    {
        private const int FlakeCount = 78;
        private readonly Flake[] _flakes = new Flake[FlakeCount];
        private readonly Random _rng = new();
        private bool _initialized;
        private float _width = 1140f;
        private float _height = 540f;
        private float _time;

        private struct Flake
        {
            public float X;
            public float Y;
            public float Radius;
            public float SpeedY;
            public float DriftX;
            public float SwayAmp;
            public float SwayFreq;
            public float Phase;
            public float BaseAlpha;
            public bool HasHalo;
        }

        private void EnsureInitialized(float width, float height)
        {
            if (width <= 1f || height <= 1f)
                return;

            if (!_initialized)
            {
                _width = width;
                _height = height;

                for (var i = 0; i < FlakeCount; i++)
                {
                    _flakes[i] = CreateFlake(randomY: true);
                }

                _initialized = true;
                return;
            }

            if (MathF.Abs(width - _width) > 2f || MathF.Abs(height - _height) > 2f)
            {
                var scaleX = width / _width;
                var scaleY = height / _height;
                for (var i = 0; i < FlakeCount; i++)
                {
                    _flakes[i].X *= scaleX;
                    _flakes[i].Y *= scaleY;
                }

                _width = width;
                _height = height;
            }
        }

        private Flake CreateFlake(bool randomY)
        {
            // Fine, delicate snow specks (depth 0 = faint tiny speck, 1 = crisp small pinpoint)
            var depth = MathF.Pow((float)_rng.NextDouble(), 1.45f);
            var radius = 0.55f + depth * 0.95f;

            return new Flake
            {
                X = (float)_rng.NextDouble() * (_width + 80f) - 40f,
                Y = randomY ? (float)_rng.NextDouble() * _height : -radius * 3f - (float)_rng.NextDouble() * 30f,
                Radius = radius,
                SpeedY = 10f + depth * 22f,
                DriftX = 3f + depth * 8f,
                SwayAmp = 5f + depth * 12f,
                SwayFreq = 0.4f + (float)_rng.NextDouble() * 0.65f,
                Phase = (float)(_rng.NextDouble() * Math.PI * 2.0),
                BaseAlpha = 0.14f + depth * 0.64f,
                HasHalo = false
            };
        }

        public void Step(float dt, float totalTime)
        {
            _time = totalTime;
            if (!_initialized)
                return;

            var wind = MathF.Sin(totalTime * 0.22f) * 6f;

            for (var i = 0; i < FlakeCount; i++)
            {
                ref var f = ref _flakes[i];
                f.Y += f.SpeedY * dt;
                f.X += (f.DriftX + wind) * dt;

                if (f.Y > _height + f.Radius * 4f)
                {
                    f = CreateFlake(randomY: false);
                }
                else if (f.X > _width + 50f)
                {
                    f.X = -40f;
                }
                else if (f.X < -50f)
                {
                    f.X = _width + 40f;
                }
            }
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            EnsureInitialized(dirtyRect.Width, dirtyRect.Height);
            if (!_initialized)
                return;

            canvas.Antialias = true;

            for (var i = 0; i < FlakeCount; i++)
            {
                ref readonly var f = ref _flakes[i];
                var drawX = f.X + MathF.Sin(_time * f.SwayFreq + f.Phase) * f.SwayAmp;
                var drawY = f.Y;

                // Soft vertical fade-in at top and fade-out at bottom
                var edgeFade = 1f;
                if (drawY < 45f)
                    edgeFade = Math.Clamp(drawY / 45f, 0f, 1f);
                else if (drawY > _height - 65f)
                    edgeFade = Math.Clamp((_height - drawY) / 65f, 0f, 1f);

                var alpha = f.BaseAlpha * edgeFade;
                if (alpha <= 0.01f)
                    continue;

                if (f.HasHalo)
                {
                    canvas.FillColor = Color.FromRgba(225, 240, 255, (int)(alpha * 0.28f * 255f));
                    canvas.FillCircle(drawX, drawY, f.Radius * 2.15f);
                }

                canvas.FillColor = Color.FromRgba(242, 248, 255, (int)(alpha * 255f));
                canvas.FillCircle(drawX, drawY, f.Radius);
            }
        }
    }
}
