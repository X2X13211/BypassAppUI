using System.Diagnostics;

namespace AntigravityBypassUI.Controls;

public sealed class PixelSplashView : GraphicsView
{
    private readonly PixelSplashDrawable _drawable = new();
    private IDispatcherTimer? _timer;
    private readonly Stopwatch _clock = new();
    private double _lastSeconds;
    private bool _completedFired;

    public event EventHandler? AnimationCompleted;

    public PixelSplashView()
    {
        Drawable = _drawable;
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

        _completedFired = false;
        _clock.Restart();
        _lastSeconds = 0;

        _timer = Dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(16);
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
        Drawable = null;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = Math.Clamp(now - _lastSeconds, 0.001, 0.04);
        _lastSeconds = now;

        _drawable.Step((float)dt, (float)now);
        Invalidate();

        if (!_completedFired && now >= 4.05)
        {
            _completedFired = true;
            AnimationCompleted?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class PixelSplashDrawable : IDrawable
    {
        private const float CrackStartTime = 0.45f;
        private const float SplitStartTime = 1.25f;
        private const float CrumbleStartTime = 1.95f;
        private const int SeamSparkCount = 64;

        private struct Particle
        {
            public float BaseX;
            public float BaseY;
            public float X;
            public float Y;
            public float Vx;
            public float Vy;
            public float Size;
            public float Alpha;
            public float CrumbleDelay;
            public float CrackTriggerTime;
            public int HalfSide; // -1 = left half, +1 = right half
            public bool IsSeamEdge;
            public bool Detached;
            public byte R;
            public byte G;
            public byte B;
        }

        private struct SeamSpark
        {
            public float X;
            public float Y;
            public float Vx;
            public float Vy;
            public float Size;
            public float TriggerTime;
            public bool Spawned;
            public float Alpha;
        }

        private readonly Particle[] _logoParticles = new Particle[SplashLogoData.Pixels.Length];
        private readonly SeamSpark[] _seamSparks = new SeamSpark[SeamSparkCount];
        private readonly (float X1, float Y1, float X2, float Y2)[] _crackSegments = new (float, float, float, float)[18];
        private readonly Random _rng = new(42);
        private bool _initialized;
        private float _width = 1140f;
        private float _height = 540f;
        private float _logoDrawSize = 240f;
        private float _time;

        private void EnsureInitialized(float width, float height)
        {
            if (width <= 1f || height <= 1f)
                return;

            if (_initialized && MathF.Abs(width - _width) <= 2f && MathF.Abs(height - _height) <= 2f)
                return;

            var firstInit = !_initialized;
            _width = width;
            _height = height;

            // Scale logo generously when maximized and keep it dead-center
            _logoDrawSize = Math.Clamp(MathF.Min(width, height) * 0.46f, 210f, 440f);
            var cellSize = _logoDrawSize / SplashLogoData.GridSize;
            var originX = (width - _logoDrawSize) * 0.5f;
            var originY = (height - _logoDrawSize) * 0.5f;
            var halfGrid = SplashLogoData.GridSize * 0.5f;
            var centerX = width * 0.5f;
            var centerY = height * 0.5f;

            // Build jagged vertical crack line through the center
            if (firstInit)
            {
                var cx = 0f;
                for (var s = 0; s < _crackSegments.Length; s++)
                {
                    var y1 = (s / (float)_crackSegments.Length) - 0.5f;
                    var y2 = ((s + 1) / (float)_crackSegments.Length) - 0.5f;
                    var nextCx = (s == _crackSegments.Length - 1) ? 0f : (float)(_rng.NextDouble() - 0.5) * 0.09f;
                    _crackSegments[s] = (cx, y1, nextCx, y2);
                    cx = nextCx;
                }
            }

            for (var i = 0; i < SplashLogoData.Pixels.Length; i++)
            {
                var spec = SplashLogoData.Pixels[i];
                var px = originX + spec.GridX * cellSize;
                var py = originY + spec.GridY * cellSize;

                // Jagged seam along the middle
                var seamJagged = MathF.Sin(spec.GridY * 0.65f) * 1.3f + ((spec.GridY * 5) % 3 - 1) * 0.6f;
                var relX = spec.GridX - (halfGrid + seamJagged);
                var isRight = relX >= 0f;
                var halfSide = isRight ? 1 : -1;

                var distFromSeam = MathF.Abs(relX) / halfGrid;
                var isSeamEdge = MathF.Abs(relX) < 1.6f;
                var normY = spec.GridY / (float)SplashLogoData.GridSize;

                if (firstInit)
                {
                    var crumbleDelay = distFromSeam * 0.34f + (float)_rng.NextDouble() * 0.24f;
                    var scatterAngle = (isRight ? 0f : MathF.PI) + (float)(_rng.NextDouble() - 0.5) * 1.5f;
                    var scatterSpeed = 50f + (float)_rng.NextDouble() * 135f;

                    _logoParticles[i] = new Particle
                    {
                        BaseX = px,
                        BaseY = py,
                        X = px,
                        Y = py,
                        Vx = MathF.Cos(scatterAngle) * scatterSpeed + halfSide * 20f,
                        Vy = MathF.Sin(scatterAngle) * scatterSpeed - (18f + (float)_rng.NextDouble() * 48f),
                        Size = MathF.Max(2.5f, cellSize * 0.96f),
                        Alpha = 1f,
                        CrumbleDelay = crumbleDelay,
                        CrackTriggerTime = CrackStartTime + normY * (SplitStartTime - CrackStartTime - 0.1f),
                        HalfSide = halfSide,
                        IsSeamEdge = isSeamEdge,
                        Detached = false,
                        R = spec.R,
                        G = spec.G,
                        B = spec.B
                    };
                }
                else if (!_logoParticles[i].Detached)
                {
                    // Re-center if window resized/maximized before crumble
                    _logoParticles[i].BaseX = px;
                    _logoParticles[i].BaseY = py;
                    _logoParticles[i].Size = MathF.Max(2.5f, cellSize * 0.96f);
                }
            }

            if (firstInit)
            {
                for (var i = 0; i < SeamSparkCount; i++)
                {
                    var frac = i / (float)SeamSparkCount;
                    var angle = (float)(_rng.NextDouble() * Math.PI * 2.0);
                    var speed = 35f + (float)_rng.NextDouble() * 110f;
                    _seamSparks[i] = new SeamSpark
                    {
                        X = centerX + (float)(_rng.NextDouble() - 0.5) * 8f,
                        Y = originY + frac * _logoDrawSize,
                        Vx = MathF.Cos(angle) * speed,
                        Vy = MathF.Sin(angle) * speed - 20f,
                        Size = _rng.NextDouble() > 0.5 ? 3.5f : 2.5f,
                        TriggerTime = CrackStartTime + frac * (SplitStartTime - CrackStartTime) + (float)_rng.NextDouble() * 0.12f,
                        Spawned = false,
                        Alpha = 0f
                    };
                }
            }

            _initialized = true;
        }

        public void Step(float dt, float totalTime)
        {
            _time = totalTime;
            if (!_initialized)
                return;

            var centerX = _width * 0.5f;
            var centerY = _height * 0.5f;

            // Update seam sparks during cracking & splitting
            for (var i = 0; i < _seamSparks.Length; i++)
            {
                ref var sp = ref _seamSparks[i];
                if (totalTime < sp.TriggerTime)
                    continue;

                if (!sp.Spawned)
                {
                    sp.Spawned = true;
                    sp.Alpha = 0.95f;
                }

                sp.Vx *= 0.96f;
                sp.Vy = sp.Vy * 0.96f + 120f * dt;
                sp.X += sp.Vx * dt;
                sp.Y += sp.Vy * dt;
                sp.Alpha = Math.Clamp(sp.Alpha - dt * 1.35f, 0f, 1f);
            }

            if (totalTime < CrackStartTime)
                return;

            // Subtle micro-shake while cracking (0.45s -> 1.25s)
            var crackTremorX = 0f;
            var crackTremorY = 0f;
            if (totalTime < SplitStartTime)
            {
                var crackProgress = (totalTime - CrackStartTime) / (SplitStartTime - CrackStartTime);
                crackTremorX = MathF.Sin(totalTime * 55f) * 1.8f * crackProgress;
                crackTremorY = MathF.Cos(totalTime * 48f) * 1.2f * crackProgress;
            }

            // Smooth split between SplitStartTime and CrumbleStartTime
            var splitT = totalTime >= SplitStartTime
                ? Math.Clamp((totalTime - SplitStartTime) / (CrumbleStartTime - SplitStartTime), 0f, 1f)
                : 0f;
            var splitEase = 1f - MathF.Pow(1f - splitT, 2.2f);
            var offsetX = splitEase * (_logoDrawSize * 0.14f);
            var offsetY = splitEase * (_logoDrawSize * 0.03f);
            var tiltAngle = splitEase * 0.16f;

            var sinceCrumble = totalTime - CrumbleStartTime;
            const float gravity = 155f;
            const float drag = 0.986f;

            for (var i = 0; i < _logoParticles.Length; i++)
            {
                ref var p = ref _logoParticles[i];

                if (!p.Detached)
                {
                    if (totalTime < SplitStartTime)
                    {
                        // During cracking, seam pixels slightly separate as the crack passes them
                        var crackGap = (p.IsSeamEdge && totalTime >= p.CrackTriggerTime) ? p.HalfSide * 2.5f : 0f;
                        p.X = p.BaseX + crackTremorX * p.HalfSide + crackGap;
                        p.Y = p.BaseY + crackTremorY;
                    }
                    else
                    {
                        var pivotX = centerX + p.HalfSide * (_logoDrawSize * 0.08f);
                        var pivotY = centerY;
                        var dx = p.BaseX - pivotX;
                        var dy = p.BaseY - pivotY;
                        var angle = p.HalfSide * tiltAngle;
                        var cos = MathF.Cos(angle);
                        var sin = MathF.Sin(angle);

                        p.X = pivotX + dx * cos - dy * sin + p.HalfSide * offsetX;
                        p.Y = pivotY + dx * sin + dy * cos + offsetY;

                        if (totalTime >= CrumbleStartTime && sinceCrumble >= p.CrumbleDelay)
                        {
                            p.Detached = true;
                        }
                    }
                }
                else
                {
                    var localElapsed = sinceCrumble - p.CrumbleDelay;
                    p.Vx *= drag;
                    p.Vy = p.Vy * drag + gravity * dt;
                    p.X += p.Vx * dt;
                    p.Y += p.Vy * dt;
                    p.Alpha = Math.Clamp(1f - localElapsed / 1.80f, 0f, 1f);
                }
            }
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            EnsureInitialized(dirtyRect.Width, dirtyRect.Height);

            // Pixelated dark background: pure black base + subtle pixel grid + twinkling dark-blue pixel motes
            canvas.FillColor = Colors.Black;
            canvas.FillRectangle(dirtyRect);

            if (!_initialized)
                return;

            canvas.Antialias = false;

            // Subtle dark pixel grid lines
            const float gridStep = 16f;
            canvas.FillColor = Color.FromRgba(18, 24, 34, 95);
            for (var x = 0f; x < _width; x += gridStep)
            {
                canvas.FillRectangle(x, 0, 1f, _height);
            }
            for (var y = 0f; y < _height; y += gridStep)
            {
                canvas.FillRectangle(0, y, _width, 1f);
            }

            var introAlpha = Math.Clamp(_time / 0.28f, 0f, 1f);

            // Draw logo pixels
            for (var i = 0; i < _logoParticles.Length; i++)
            {
                ref readonly var p = ref _logoParticles[i];
                var alpha = p.Detached ? p.Alpha : introAlpha;
                if (alpha <= 0.01f)
                    continue;

                canvas.FillColor = Color.FromRgba(p.R, p.G, p.B, (int)(alpha * 255f));
                canvas.FillRectangle(p.X, p.Y, p.Size, p.Size);
            }

            // Draw progressive glowing pixel crack during CrackStartTime -> SplitStartTime
            if (_time >= CrackStartTime && _time < SplitStartTime + 0.22f)
            {
                var crackProgress = Math.Clamp((_time - CrackStartTime) / (SplitStartTime - CrackStartTime), 0f, 1f);
                var fadeOut = _time > SplitStartTime
                    ? Math.Clamp(1f - (_time - SplitStartTime) / 0.22f, 0f, 1f)
                    : 1f;

                var centerX = _width * 0.5f;
                var centerY = _height * 0.5f;
                var visibleCount = (int)MathF.Ceiling(crackProgress * _crackSegments.Length);

                for (var s = 0; s < visibleCount && s < _crackSegments.Length; s++)
                {
                    var seg = _crackSegments[s];
                    var x1 = centerX + seg.X1 * _logoDrawSize;
                    var y1 = centerY + seg.Y1 * _logoDrawSize;
                    var x2 = centerX + seg.X2 * _logoDrawSize;
                    var y2 = centerY + seg.Y2 * _logoDrawSize;

                    // Draw pixelated crack steps along segment
                    const int steps = 4;
                    for (var k = 0; k < steps; k++)
                    {
                        var f = k / (float)steps;
                        var px = x1 + (x2 - x1) * f;
                        var py = y1 + (y2 - y1) * f;
                        canvas.FillColor = Color.FromRgba(175, 235, 255, (int)(220f * fadeOut));
                        canvas.FillRectangle(px - 1.5f, py - 1.5f, 3f, 3f);
                    }
                }
            }

            // Draw fine pixel sparks popping from the crack
            for (var i = 0; i < _seamSparks.Length; i++)
            {
                ref readonly var sp = ref _seamSparks[i];
                if (!sp.Spawned || sp.Alpha <= 0.01f)
                    continue;

                canvas.FillColor = Color.FromRgba(170, 232, 255, (int)(sp.Alpha * 255f));
                canvas.FillRectangle(sp.X, sp.Y, sp.Size, sp.Size);
            }
        }
    }
}
