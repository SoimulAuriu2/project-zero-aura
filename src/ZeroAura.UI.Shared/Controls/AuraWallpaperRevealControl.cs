using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ZeroAura.Core.Models;
using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.UI.Shared.Controls;

/// <summary>
/// Hyprland swww-inspired dual-layer wallpaper reveal control driven by Apple-style
/// critically damped spring physics. Stores _latestImage and immediately paints when
/// becoming visible or when unmeasured so the preview is NEVER left blank/black.
/// </summary>
public sealed class AuraWallpaperRevealControl : Grid
{
    private readonly Image _underImage;
    private readonly Image _overImage;
    private readonly AuraSpringAnimator _spring;

    private AuraWallpaperTransition _activeTransition = AuraWallpaperTransition.Grow;
    private Point _activeOrigin = new(0.5, 0.5);
    private bool _midpointFired;
    private Action? _onMidpoint;
    private Action? _onCompleted;
    private ImageSource? _pendingTarget;
    private ImageSource? _latestImage;

    public AuraWallpaperRevealControl()
    {
        ClipToBounds = true;

        _underImage = new Image
        {
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(_underImage, BitmapScalingMode.HighQuality);

        _overImage = new Image
        {
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            SnapsToDevicePixels = true,
            Opacity = 0.0,
            Visibility = Visibility.Collapsed
        };
        RenderOptions.SetBitmapScalingMode(_overImage, BitmapScalingMode.HighQuality);

        Children.Add(_underImage);
        Children.Add(_overImage);

        _spring = new AuraSpringAnimator(0.0, OnSpringFrame, dampingRatio: 1.0, response: 0.48, epsilon: 0.004);
        Unloaded += (_, _) => _spring.Stop();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && _underImage.Source == null && _latestImage != null)
            {
                SetImageImmediate(_latestImage);
            }
        };
    }

    public ImageSource? CurrentImage => _pendingTarget ?? _latestImage ?? _underImage.Source;

    public void SetImageImmediate(ImageSource? image)
    {
        _spring.Stop();
        _latestImage = image;
        _pendingTarget = null;
        _onMidpoint = null;
        _onCompleted = null;
        _underImage.Source = image;
        _underImage.Opacity = 1.0;
        _overImage.Source = null;
        _overImage.OpacityMask = null;
        _overImage.Clip = null;
        _overImage.Opacity = 0.0;
        _overImage.Visibility = Visibility.Collapsed;
    }

    public void TransitionTo(
        ImageSource newImage,
        AuraWallpaperTransition transition,
        Point normalizedOrigin,
        Action? onMidpoint = null,
        Action? onCompleted = null,
        double? customResponse = null)
    {
        if (newImage == null)
        {
            return;
        }

        _latestImage = newImage;

        // If hidden, unmeasured, or currently empty, paint immediately instead of animating over black!
        if (!IsVisible || _underImage.Source == null || ActualWidth <= 1 || ActualHeight <= 1)
        {
            SetImageImmediate(newImage);
            onMidpoint?.Invoke();
            onCompleted?.Invoke();
            return;
        }

        // If transitioning while already animating, promote previous pending image seamlessly
        if (_pendingTarget != null)
        {
            _underImage.Source = _pendingTarget;
        }

        _pendingTarget = newImage;
        _activeOrigin = new Point(Clamp01(normalizedOrigin.X), Clamp01(normalizedOrigin.Y));
        _activeTransition = AuraMotion.ShouldReduceMotion ? AuraWallpaperTransition.Fade : transition;
        _midpointFired = false;
        _onMidpoint = onMidpoint;
        _onCompleted = onCompleted;

        _overImage.Source = newImage;
        _overImage.OpacityMask = null;
        _overImage.Clip = null;
        _overImage.Visibility = Visibility.Visible;
        _overImage.Opacity = _activeTransition == AuraWallpaperTransition.Fade ? 0.0 : 1.0;

        if (_activeTransition == AuraWallpaperTransition.Fade)
        {
            _spring.Configure(dampingRatio: 1.0, response: AuraMotion.ShouldReduceMotion ? 0.22 : (customResponse ?? 0.34), epsilon: 0.006);
        }
        else
        {
            _spring.Configure(dampingRatio: 1.0, response: customResponse ?? 0.48, epsilon: 0.004);
        }

        _spring.SnapTo(0.0);
        ApplyRevealFrame(0.0);
        _spring.SetTarget(1.0);
    }

    /// <summary>
    /// Replays a transition visibly by painting a distinct contrast base image first and
    /// springing the target image over it (so Replay never animates an image over itself).
    /// </summary>
    public void ReplayFrom(
        ImageSource underImage,
        ImageSource overImage,
        AuraWallpaperTransition transition,
        Point normalizedOrigin)
    {
        if (overImage == null) return;
        SetImageImmediate(underImage ?? overImage);
        TransitionTo(overImage, transition, normalizedOrigin);
    }

    public void SetPreviewTransitionFrame(
        ImageSource underImage,
        ImageSource overImage,
        AuraWallpaperTransition transition,
        Point normalizedOrigin,
        double progress)
    {
        _spring.Stop();
        _latestImage = overImage;
        _pendingTarget = overImage;
        _activeTransition = transition;
        _activeOrigin = new Point(Clamp01(normalizedOrigin.X), Clamp01(normalizedOrigin.Y));
        _underImage.Source = underImage;
        _underImage.Opacity = 1.0;
        _overImage.Source = overImage;
        _overImage.OpacityMask = null;
        _overImage.Clip = null;
        _overImage.Visibility = Visibility.Visible;
        _overImage.Opacity = transition == AuraWallpaperTransition.Fade ? Clamp01(progress) : 1.0;
        ApplyRevealFrame(Clamp01(progress));
    }

    private void OnSpringFrame(double progress)
    {
        double t = Clamp01(progress);
        ApplyRevealFrame(t);

        if (!_midpointFired && t >= 0.38)
        {
            _midpointFired = true;
            _onMidpoint?.Invoke();
        }

        if (t >= 0.996)
        {
            if (!_midpointFired)
            {
                _midpointFired = true;
                _onMidpoint?.Invoke();
            }

            var finalImg = _pendingTarget ?? _latestImage;
            var done = _onCompleted;
            _pendingTarget = null;
            _onMidpoint = null;
            _onCompleted = null;

            _underImage.Source = finalImg;
            _underImage.Opacity = 1.0;
            _overImage.OpacityMask = null;
            _overImage.Clip = null;
            _overImage.Opacity = 0.0;
            _overImage.Visibility = Visibility.Collapsed;
            _overImage.Source = null;

            done?.Invoke();
        }
    }

    private void ApplyRevealFrame(double t)
    {
        switch (_activeTransition)
        {
            case AuraWallpaperTransition.Grow:
                ApplyRadialMask(_activeOrigin, t, invert: false);
                break;

            case AuraWallpaperTransition.Center:
                ApplyRadialMask(new Point(0.5, 0.5), t, invert: false);
                break;

            case AuraWallpaperTransition.Outer:
                ApplyRadialMask(new Point(0.5, 0.5), t, invert: true);
                break;

            case AuraWallpaperTransition.Wipe:
                ApplyWipeMask(t);
                break;

            case AuraWallpaperTransition.Wave:
                ApplyWaveClip(t);
                break;

            case AuraWallpaperTransition.Fade:
            default:
                _overImage.OpacityMask = null;
                _overImage.Clip = null;
                _overImage.Opacity = t;
                break;
        }
    }

    private void ApplyRadialMask(Point center, double t, bool invert)
    {
        _overImage.Clip = null;
        _overImage.Opacity = 1.0;

        var brush = new RadialGradientBrush
        {
            Center = center,
            GradientOrigin = center,
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };

        if (!invert)
        {
            double radius = 0.001 + (1.58 * t);
            brush.RadiusX = radius;
            brush.RadiusY = radius;
            brush.GradientStops.Add(new GradientStop(Colors.White, 0.0));
            brush.GradientStops.Add(new GradientStop(Colors.White, 0.86));
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));
        }
        else
        {
            double holeRadius = Math.Max(0.001, 1.52 * (1.0 - t));
            brush.RadiusX = holeRadius;
            brush.RadiusY = holeRadius;
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.0));
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0.82));
            brush.GradientStops.Add(new GradientStop(Colors.White, 1.0));
        }

        brush.Freeze();
        _overImage.OpacityMask = brush;
    }

    private void ApplyWipeMask(double t)
    {
        _overImage.Clip = null;
        _overImage.Opacity = 1.0;

        double edge = -0.14 + (1.30 * t);
        double feather = 0.14;

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.18),
            EndPoint = new Point(1.0, 0.82),
            MappingMode = BrushMappingMode.RelativeToBoundingBox
        };

        brush.GradientStops.Add(new GradientStop(Colors.White, Math.Max(0.0, edge - feather)));
        brush.GradientStops.Add(new GradientStop(Colors.White, Math.Max(0.0, edge)));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, Math.Min(1.0, edge + feather)));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));

        brush.Freeze();
        _overImage.OpacityMask = brush;
    }

    private void ApplyWaveClip(double t)
    {
        _overImage.OpacityMask = null;
        _overImage.Opacity = 1.0;

        double w = ActualWidth > 1 ? ActualWidth : 1280;
        double h = ActualHeight > 1 ? ActualHeight : 720;

        double amp = Math.Max(28.0, w * 0.055);
        double xBase = (-amp * 1.4) + (w + amp * 2.8) * t;

        var geo = new PathGeometry();
        var fig = new PathFigure { StartPoint = new Point(0, 0), IsClosed = true };
        fig.Segments.Add(new LineSegment(new Point(xBase + amp * 0.6, 0), true));

        const int waves = 3;
        double segH = h / waves;
        for (int i = 0; i < waves; i++)
        {
            double y0 = i * segH;
            double yMid = y0 + segH * 0.5;
            double y1 = y0 + segH;
            double dir = (i % 2 == 0) ? 1.0 : -1.0;
            fig.Segments.Add(new BezierSegment(
                new Point(xBase + dir * amp, y0 + segH * 0.22),
                new Point(xBase - dir * amp, yMid + segH * 0.28),
                new Point(xBase + dir * amp * 0.15, y1),
                true));
        }

        fig.Segments.Add(new LineSegment(new Point(0, h), true));
        geo.Figures.Add(fig);
        geo.Freeze();
        _overImage.Clip = geo;
    }

    private static double Clamp01(double v) => v < 0.0 ? 0.0 : (v > 1.0 ? 1.0 : v);
}
