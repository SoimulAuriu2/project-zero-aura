using System.Diagnostics;
using System.Windows.Media;

namespace ZeroAura.UI.Shared.Helpers;

public readonly struct SpringState
{
    public SpringState(double value, double velocity)
    {
        Value = value;
        Velocity = velocity;
    }

    public double Value { get; }
    public double Velocity { get; }
}

/// <summary>
/// Pure deterministic Apple-style spring physics using designer parameters (dampingRatio, response),
/// momentum projection, and progressive rubber-band boundary damping.
/// </summary>
public static class AuraSpringMath
{
    private const double MaxSubStepSeconds = 1.0 / 120.0;

    public static SpringState Step(
        SpringState current,
        double target,
        double dtSeconds,
        double dampingRatio = 1.0,
        double response = 0.35)
    {
        if (dtSeconds <= 0.0)
        {
            return current;
        }

        double safeResponse = response < 0.05 ? 0.05 : response;
        double safeDampingRatio = dampingRatio < 0.1 ? 0.1 : dampingRatio;
        double clampedDt = dtSeconds > 0.1 ? 0.1 : dtSeconds;

        double omega = (2.0 * Math.PI) / safeResponse;
        double stiffness = omega * omega;
        double damping = 2.0 * safeDampingRatio * omega;

        int steps = (int)Math.Ceiling(clampedDt / MaxSubStepSeconds);
        if (steps < 1) steps = 1;
        double h = clampedDt / steps;

        double x = current.Value;
        double v = current.Velocity;

        for (int i = 0; i < steps; i++)
        {
            double displacement = x - target;
            double accel = (-stiffness * displacement) - (damping * v);
            v += accel * h;
            x += v * h;
        }

        return new SpringState(x, v);
    }

    public static bool IsSettled(SpringState state, double target, double epsilon = 0.05)
    {
        return Math.Abs(state.Value - target) <= epsilon && Math.Abs(state.Velocity) <= epsilon * 2.0;
    }

    /// <summary>
    /// Apple WWDC Designing Fluid Interfaces exponential-decay momentum projection.
    /// decelerationRate ~ 0.998 for normal scroll feel; 0.99 for snappier snap.
    /// </summary>
    public static double ProjectMomentum(double initialVelocityPerSec, double decelerationRate = 0.998)
    {
        double safeDecel = decelerationRate <= 0.0 ? 0.001 : (decelerationRate >= 1.0 ? 0.9999 : decelerationRate);
        return (initialVelocityPerSec / 1000.0) * safeDecel / (1.0 - safeDecel);
    }

    /// <summary>
    /// Apple progressive soft-boundary resistance formula.
    /// </summary>
    public static double Rubberband(double overshoot, double dimension, double constant = 0.55)
    {
        if (dimension <= 0.0)
        {
            return 0.0;
        }

        return (overshoot * dimension * constant) / (dimension + constant * Math.Abs(overshoot));
    }
}

/// <summary>
/// Display-synced interruptible spring animator backed by a single shared static
/// CompositionTarget.Rendering loop so multiple active springs pay zero duplicate subscription cost.
/// Retargeting preserves current on-screen presentation value and velocity.
/// </summary>
public sealed class AuraSpringAnimator : IDisposable
{
    private static readonly List<AuraSpringAnimator> ActiveAnimators = new();
    private static readonly List<AuraSpringAnimator> RenderScratch = new();
    private static readonly Stopwatch SharedClock = new();
    private static bool _sharedSubscribed;
    private static double _sharedLastTimestampSec;

    private readonly Action<double> _onFrame;
    private SpringState _state;
    private double _target;
    private double _dampingRatio;
    private double _response;
    private double _epsilon;
    private bool _running;
    private int _framesSinceStart;
    private bool _disposed;

    public AuraSpringAnimator(
        double initialValue,
        Action<double> onFrame,
        double dampingRatio = 1.0,
        double response = 0.35,
        double epsilon = 0.05)
    {
        _state = new SpringState(initialValue, 0.0);
        _target = initialValue;
        _onFrame = onFrame ?? throw new ArgumentNullException(nameof(onFrame));
        _dampingRatio = dampingRatio;
        _response = response;
        _epsilon = epsilon;
    }

    public double Value => _state.Value;
    public double Velocity => _state.Velocity;
    public double Target => _target;
    public bool IsRunning => _running;

    public void Configure(double dampingRatio, double response, double epsilon = 0.05)
    {
        _dampingRatio = dampingRatio;
        _response = response;
        _epsilon = epsilon;
    }

    public void SetTarget(double target, double? injectVelocity = null)
    {
        if (_disposed)
        {
            return;
        }

        _target = target;
        if (injectVelocity.HasValue)
        {
            _state = new SpringState(_state.Value, injectVelocity.Value);
        }

        if (AuraMotion.ShouldReduceMotion)
        {
            Stop();
            _state = new SpringState(target, 0.0);
            _onFrame(target);
            return;
        }

        if (AuraSpringMath.IsSettled(_state, _target, _epsilon))
        {
            Stop();
            _state = new SpringState(target, 0.0);
            _onFrame(target);
            return;
        }

        if (!_running)
        {
            _running = true;
            _framesSinceStart = 0;
            ActiveAnimators.Add(this);
            EnsureSharedLoopStarted();
        }
    }

    public void SnapTo(double value)
    {
        Stop();
        _target = value;
        _state = new SpringState(value, 0.0);
        _onFrame(value);
    }

    public void Stop()
    {
        if (_running)
        {
            _running = false;
            ActiveAnimators.Remove(this);
            StopSharedLoopIfIdle();
        }
    }

    private static void EnsureSharedLoopStarted()
    {
        if (_sharedSubscribed) return;
        _sharedSubscribed = true;
        SharedClock.Restart();
        _sharedLastTimestampSec = 0.0;
        CompositionTarget.Rendering += OnSharedRendering;
    }

    private static void StopSharedLoopIfIdle()
    {
        if (!_sharedSubscribed || ActiveAnimators.Count > 0) return;
        _sharedSubscribed = false;
        CompositionTarget.Rendering -= OnSharedRendering;
        SharedClock.Stop();
    }

    private static void OnSharedRendering(object? sender, EventArgs e)
    {
        if (ActiveAnimators.Count == 0)
        {
            StopSharedLoopIfIdle();
            return;
        }

        double nowSec = SharedClock.Elapsed.TotalSeconds;
        double dt = nowSec - _sharedLastTimestampSec;
        _sharedLastTimestampSec = nowSec;
        if (dt <= 0.0) return;

        // Copy into reusable scratch buffer so callbacks may safely call SetTarget/Stop/Dispose.
        RenderScratch.Clear();
        RenderScratch.AddRange(ActiveAnimators);

        for (int i = 0; i < RenderScratch.Count; i++)
        {
            var anim = RenderScratch[i];
            if (anim._disposed || !anim._running) continue;

            // The first frames can be late (Show, layout, DIB setup); small steps there keep the start from jumping.
            double stepDt = anim._framesSinceStart == 0 ? 1.0 / 120.0 : Math.Min(dt, anim._framesSinceStart < 4 ? 1.0 / 60.0 : 0.025);
            anim._framesSinceStart++;

            anim._state = AuraSpringMath.Step(anim._state, anim._target, stepDt, anim._dampingRatio, anim._response);
            if (AuraSpringMath.IsSettled(anim._state, anim._target, anim._epsilon))
            {
                anim._state = new SpringState(anim._target, 0.0);
                double settled = anim._target;
                anim.Stop();
                anim._onFrame(settled);
            }
            else
            {
                anim._onFrame(anim._state.Value);
            }
        }

        RenderScratch.Clear();
        StopSharedLoopIfIdle();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
