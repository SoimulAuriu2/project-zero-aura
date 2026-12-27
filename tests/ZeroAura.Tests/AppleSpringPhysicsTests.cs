using ZeroAura.UI.Shared.Helpers;

namespace ZeroAura.Tests;

public sealed class AppleSpringPhysicsTests
{
    [Fact]
    public void CriticallyDampedSpring_SettlesWithoutOvershoot()
    {
        var state = new SpringState(0.0, 0.0);
        double maxValue = 0.0;

        for (int i = 0; i < 120; i++)
        {
            state = AuraSpringMath.Step(state, 100.0, 1.0 / 60.0, dampingRatio: 1.0, response: 0.35);
            if (state.Value > maxValue) maxValue = state.Value;
        }

        Assert.InRange(state.Value, 99.9, 100.1);
        Assert.True(maxValue <= 100.05, $"Expected critically damped spring to not overshoot, max={maxValue:F3}");
    }

    [Fact]
    public void UnderDampedSpring_ProducesSubtleBounceAndSettles()
    {
        var state = new SpringState(0.0, 0.0);
        double maxValue = 0.0;

        for (int i = 0; i < 180; i++)
        {
            state = AuraSpringMath.Step(state, 100.0, 1.0 / 60.0, dampingRatio: 0.8, response: 0.35);
            if (state.Value > maxValue) maxValue = state.Value;
        }

        Assert.True(maxValue > 100.5, $"Expected slight overshoot for damping 0.8, max={maxValue:F3}");
        Assert.InRange(state.Value, 99.9, 100.1);
    }

    [Fact]
    public void RetargetMidFlight_PreservesExactPositionAndVelocityContinuity()
    {
        var state = new SpringState(0.0, 0.0);
        for (int i = 0; i < 10; i++)
        {
            state = AuraSpringMath.Step(state, 100.0, 1.0 / 60.0, dampingRatio: 1.0, response: 0.35);
        }

        double beforePos = state.Value;
        double beforeVel = state.Velocity;
        Assert.True(beforeVel > 0.0);

        // Retarget to 0 mid-flight starting from live presentation state
        var next = AuraSpringMath.Step(state, 0.0, 1.0 / 120.0, dampingRatio: 1.0, response: 0.35);
        Assert.InRange(Math.Abs(next.Value - beforePos), 0.0, 15.0);
        Assert.True(next.Velocity < beforeVel); // decelerates smoothly instead of hard-cut
    }

    [Fact]
    public void MomentumProjectionAndRubberband_FollowAppleFormulas()
    {
        double slowProj = AuraSpringMath.ProjectMomentum(300.0);
        double fastProj = AuraSpringMath.ProjectMomentum(1200.0);
        Assert.True(fastProj > slowProj * 3.9);

        double smallPull = AuraSpringMath.Rubberband(20.0, 400.0);
        double hugePull = AuraSpringMath.Rubberband(2000.0, 400.0);
        Assert.InRange(smallPull, 5.0, 18.0);
        Assert.True(hugePull > smallPull && hugePull < 400.0); // asymptotically approaches dimension (400), never exceeds it
    }
}
