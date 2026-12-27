using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ZeroAura.UI.Shared.Helpers;

/// <summary>
/// GPU-composited, interruptible, reduced-motion-aware UI transitions.
/// Uses cubic-bezier(0.23, 1, 0.32, 1) ease-out curves and animates only Opacity and RenderTransform.
/// Never starts entrances from scale(0).
/// </summary>
public static class AuraMotion
{
    private static readonly KeySpline StrongEaseOut = CreateFrozenSpline(0.23, 1.0, 0.32, 1.0);

    public static bool ReducedMotionEnabled { get; set; }

    public static bool ShouldReduceMotion => ReducedMotionEnabled || !SystemParameters.ClientAreaAnimation;

    private static KeySpline CreateFrozenSpline(double x1, double y1, double x2, double y2)
    {
        var spline = new KeySpline(x1, y1, x2, y2);
        spline.Freeze();
        return spline;
    }

    public static void AnimateViewEnter(
        UIElement target,
        double offsetY = 8.0,
        double startScale = 0.97,
        int durationMs = 200)
    {
        if (target == null)
        {
            return;
        }

        if (ShouldReduceMotion)
        {
            AnimateStateCrossFade(target, 120);
            return;
        }

        EnsureTransformGroup(target, out ScaleTransform scale, out TranslateTransform translate);
        TimeSpan duration = TimeSpan.FromMilliseconds(durationMs);
        double clampedStartScale = startScale < 0.85 ? 0.85 : (startScale > 1.0 ? 1.0 : startScale);

        var opacityAnim = CreateSplineAnimation(0.0, 1.0, duration);
        var translateAnim = CreateSplineAnimation(offsetY, 0.0, duration);
        var scaleXAnim = CreateSplineAnimation(clampedStartScale, 1.0, duration);
        var scaleYAnim = CreateSplineAnimation(clampedStartScale, 1.0, duration);

        opacityAnim.Completed += (_, _) =>
        {
            target.BeginAnimation(UIElement.OpacityProperty, null);
            target.Opacity = 1.0;
        };

        target.BeginAnimation(UIElement.OpacityProperty, opacityAnim, HandoffBehavior.SnapshotAndReplace);
        translate.BeginAnimation(TranslateTransform.YProperty, translateAnim, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleXAnim, HandoffBehavior.SnapshotAndReplace);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleYAnim, HandoffBehavior.SnapshotAndReplace);
    }

    public static void AnimateStateCrossFade(UIElement target, int durationMs = 150)
    {
        if (target == null)
        {
            return;
        }

        if (!SystemParameters.ClientAreaAnimation)
        {
            target.Opacity = 1.0;
            return;
        }

        var anim = CreateSplineAnimation(0.72, 1.0, TimeSpan.FromMilliseconds(durationMs));
        anim.Completed += (_, _) =>
        {
            target.BeginAnimation(UIElement.OpacityProperty, null);
            target.Opacity = 1.0;
        };
        target.BeginAnimation(UIElement.OpacityProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    public static void AnimateIndicatorSlide(TranslateTransform transform, double targetY, int durationMs = 200)
    {
        if (transform == null)
        {
            return;
        }

        if (ShouldReduceMotion)
        {
            transform.BeginAnimation(TranslateTransform.YProperty, null);
            transform.Y = targetY;
            return;
        }

        double currentY = transform.Y;
        var anim = CreateSplineAnimation(currentY, targetY, TimeSpan.FromMilliseconds(durationMs));
        transform.BeginAnimation(TranslateTransform.YProperty, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private static DoubleAnimationUsingKeyFrames CreateSplineAnimation(double from, double to, TimeSpan duration)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(duration), StrongEaseOut));
        Timeline.SetDesiredFrameRate(anim, 60);
        return anim;
    }

    private static void EnsureTransformGroup(
        UIElement target,
        out ScaleTransform scale,
        out TranslateTransform translate)
    {
        if (target.RenderTransform is TransformGroup group &&
            !group.IsFrozen &&
            group.Children.Count == 2 &&
            group.Children[0] is ScaleTransform existingScale &&
            group.Children[1] is TranslateTransform existingTranslate)
        {
            scale = existingScale;
            translate = existingTranslate;
            return;
        }

        scale = new ScaleTransform(1.0, 1.0);
        translate = new TranslateTransform(0.0, 0.0);
        var created = new TransformGroup();
        created.Children.Add(scale);
        created.Children.Add(translate);

        target.RenderTransformOrigin = new Point(0.5, 0.5);
        target.RenderTransform = created;
    }
}
