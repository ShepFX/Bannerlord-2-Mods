using System;

namespace MovingDismount;

/// <summary>
/// One pose of the rider, in degrees. The root turns are applied twist first, then lean, pitch and yaw.
/// Pitch is a forward somersault, hips and arms are measured forward from hanging straight down.
/// </summary>
internal struct RiderPose
{
    public float Yaw, Pitch, Lean, Twist;
    public float Spine, Neck, Toes;
    public float HipL, SpreadL, KneeL, HipR, SpreadR, KneeR;
    public float ArmL, ArmOutL, ElbowL, ArmR, ArmOutR, ElbowR;

    public static RiderPose Blend(in RiderPose a, in RiderPose b, float t) => new()
    {
        Yaw = Mix(a.Yaw, b.Yaw, t),
        Pitch = Mix(a.Pitch, b.Pitch, t),
        Lean = Mix(a.Lean, b.Lean, t),
        Twist = Mix(a.Twist, b.Twist, t),
        Spine = Mix(a.Spine, b.Spine, t),
        Neck = Mix(a.Neck, b.Neck, t),
        Toes = Mix(a.Toes, b.Toes, t),
        HipL = Mix(a.HipL, b.HipL, t),
        SpreadL = Mix(a.SpreadL, b.SpreadL, t),
        KneeL = Mix(a.KneeL, b.KneeL, t),
        HipR = Mix(a.HipR, b.HipR, t),
        SpreadR = Mix(a.SpreadR, b.SpreadR, t),
        KneeR = Mix(a.KneeR, b.KneeR, t),
        ArmL = Mix(a.ArmL, b.ArmL, t),
        ArmOutL = Mix(a.ArmOutL, b.ArmOutL, t),
        ElbowL = Mix(a.ElbowL, b.ElbowL, t),
        ArmR = Mix(a.ArmR, b.ArmR, t),
        ArmOutR = Mix(a.ArmOutR, b.ArmOutR, t),
        ElbowR = Mix(a.ElbowR, b.ElbowR, t),
    };

    public RiderPose Turned(float pitch, float lean = 0f, float twist = 0f)
    {
        RiderPose pose = this;
        pose.Pitch = pitch;
        pose.Lean = lean;
        pose.Twist = twist;
        return pose;
    }

    private static float Mix(float a, float b, float t) => a + ((b - a) * t);
}

internal readonly struct ClipKey
{
    public readonly float Time;
    public readonly float Travel;
    public readonly float Bounce;
    public readonly RiderPose Pose;

    /// <param name="time">Seconds from leaving the saddle.</param>
    /// <param name="travel">Share of the clip's distance covered by now.</param>
    /// <param name="bounce">Height of the body above the ground, in metres.</param>
    /// <param name="pose">Pose at this time.</param>
    public ClipKey(float time, float travel, float bounce, RiderPose pose)
    {
        Time = time;
        Travel = travel;
        Bounce = bounce;
        Pose = pose;
    }
}

internal sealed class DismountClip
{
    private readonly ClipKey[] _keys;

    public readonly string Name;
    public readonly float LandTime;
    public readonly bool EndsOnBack;

    private DismountClip(string name, float landTime, bool endsOnBack, params ClipKey[] keys)
    {
        Name = name;
        LandTime = landTime;
        EndsOnBack = endsOnBack;
        _keys = keys;
    }

    public float Duration => _keys[_keys.Length - 1].Time;

    public RiderPose Sample(float time, out float travel, out float bounce)
    {
        int next = 1;
        while (next < _keys.Length - 1 && _keys[next].Time < time)
        {
            next++;
        }

        ClipKey a = _keys[next - 1];
        ClipKey b = _keys[next];
        float t = Math.Max(0f, Math.Min(1f, (time - a.Time) / (b.Time - a.Time)));
        travel = a.Travel + ((b.Travel - a.Travel) * t);
        bounce = a.Bounce + ((b.Bounce - a.Bounce) * t);
        RiderPose pose = RiderPose.Blend(a.Pose, b.Pose, t * t * (3f - (2f * t)));

        // Easing every key would make a roll stop and start, so the root turns keep a steady speed.
        pose.Pitch = a.Pose.Pitch + ((b.Pose.Pitch - a.Pose.Pitch) * t);
        pose.Twist = a.Pose.Twist + ((b.Pose.Twist - a.Pose.Twist) * t);
        return pose;
    }

    private static readonly RiderPose Saddle = new()
    {
        Spine = 8f,
        HipL = 62f, SpreadL = 32f, KneeL = 68f,
        HipR = 62f, SpreadR = 32f, KneeR = 68f,
        ArmL = 35f, ArmOutL = 12f, ElbowL = 60f,
        ArmR = 35f, ArmOutR = 12f, ElbowR = 60f,
    };

    private static readonly RiderPose Stand = new()
    {
        SpreadL = 5f, SpreadR = 5f, KneeL = 4f, KneeR = 4f, HipL = 3f, HipR = 3f,
        ArmOutL = 12f, ArmOutR = 12f, ElbowL = 18f, ElbowR = 18f, ArmL = 4f, ArmR = 4f,
    };

    // The right leg comes back and over the saddle while the hands push off its front.
    private static readonly RiderPose LegOver = new()
    {
        Pitch = 28f, Lean = -12f, Spine = 18f, Neck = -20f, Toes = 25f,
        HipL = 18f, SpreadL = 4f, KneeL = 18f,
        HipR = -42f, SpreadR = 52f, KneeR = 38f,
        ArmL = 62f, ArmOutL = 14f, ElbowL = 20f,
        ArmR = 66f, ArmOutR = 10f, ElbowR = 22f,
    };

    private static readonly RiderPose DropDown = new()
    {
        Pitch = 6f, Spine = 8f, Neck = -4f, Toes = 28f,
        HipL = 24f, SpreadL = 8f, KneeL = 28f,
        HipR = 12f, SpreadR = 10f, KneeR = 26f,
        ArmL = 25f, ArmOutL = 42f, ElbowL = 35f,
        ArmR = 20f, ArmOutR = 48f, ElbowR = 35f,
    };

    private static readonly RiderPose Absorb = new()
    {
        Pitch = 22f, Spine = 22f, Neck = -22f, Toes = -16f,
        HipL = 72f, SpreadL = 10f, KneeL = 78f,
        HipR = 62f, SpreadR = 12f, KneeR = 80f,
        ArmL = 20f, ArmOutL = 38f, ElbowL = 40f,
        ArmR = 10f, ArmOutR = 42f, ElbowR = 40f,
    };

    private static readonly RiderPose Dive = new()
    {
        Pitch = 48f, Lean = 8f, Spine = 26f, Neck = 18f, Toes = 25f,
        HipL = 40f, SpreadL = 8f, KneeL = 46f,
        HipR = 26f, SpreadR = 12f, KneeR = 56f,
        ArmL = 105f, ArmOutL = 14f, ElbowL = 30f,
        ArmR = 110f, ArmOutR = 10f, ElbowR = 40f,
    };

    private static readonly RiderPose Tuck = new()
    {
        Spine = 72f, Neck = 58f, Toes = 15f,
        HipL = 112f, SpreadL = 9f, KneeL = 122f,
        HipR = 104f, SpreadR = 9f, KneeR = 116f,
        ArmL = 62f, ArmOutL = 14f, ElbowL = 82f,
        ArmR = 58f, ArmOutR = 14f, ElbowR = 88f,
    };

    private static readonly RiderPose RiseFromRoll = new()
    {
        Pitch = 22f, Spine = 24f, Neck = -14f, Toes = -18f,
        HipL = 98f, SpreadL = 10f, KneeL = 104f,
        HipR = 52f, SpreadR = 10f, KneeR = 96f,
        ArmL = 38f, ArmOutL = 24f, ElbowL = 50f,
        ArmR = 8f, ArmOutR = 30f, ElbowR = 45f,
    };

    private static readonly RiderPose Thrown = new()
    {
        Pitch = 62f, Lean = 14f, Twist = 12f, Spine = 6f, Neck = -22f, Toes = 25f,
        HipL = 6f, SpreadL = 24f, KneeL = 42f,
        HipR = -14f, SpreadR = 30f, KneeR = 64f,
        ArmL = 128f, ArmOutL = 30f, ElbowL = 24f,
        ArmR = 96f, ArmOutR = 52f, ElbowR = 32f,
    };

    private static readonly RiderPose Crumple = new()
    {
        Spine = 46f, Neck = 44f, Toes = 18f,
        HipL = 58f, SpreadL = 20f, KneeL = 74f,
        HipR = 24f, SpreadR = 30f, KneeR = 38f,
        ArmL = 92f, ArmOutL = 38f, ElbowL = 58f,
        ArmR = 48f, ArmOutR = 62f, ElbowR = 32f,
    };

    private static readonly RiderPose Flail = new()
    {
        Spine = 14f, Neck = 26f, Toes = 22f,
        HipL = 12f, SpreadL = 30f, KneeL = 34f,
        HipR = 54f, SpreadR = 18f, KneeR = 72f,
        ArmL = 36f, ArmOutL = 70f, ElbowL = 28f,
        ArmR = 104f, ArmOutR = 44f, ElbowR = 52f,
    };

    private static readonly RiderPose OnBack = new()
    {
        Spine = 4f, Neck = 14f, Toes = 22f,
        HipL = 12f, SpreadL = 12f, KneeL = 22f,
        HipR = 34f, SpreadR = 14f, KneeR = 58f,
        ArmL = 6f, ArmOutL = 46f, ElbowL = 34f,
        ArmR = 10f, ArmOutR = 38f, ElbowR = 44f,
    };

    /// <summary>Getting off a slow horse: swing the leg over, drop, land on the feet.</summary>
    public static readonly DismountClip JumpOff = new(
        "jump off", 0.50f, false,
        new ClipKey(0.00f, 0.00f, 0f, Saddle),
        new ClipKey(0.22f, 0.30f, 0f, LegOver),
        new ClipKey(0.40f, 0.78f, 0f, DropDown),
        new ClipKey(0.50f, 0.92f, 0f, DropDown),
        new ClipKey(0.62f, 0.98f, 0f, Absorb),
        new ClipKey(0.92f, 1.00f, 0f, Stand),
        new ClipKey(1.02f, 1.00f, 0f, Stand));

    /// <summary>Getting off a moving horse: dive, roll once over the shoulder and come up on the feet.</summary>
    public static readonly DismountClip Roll = new(
        "roll", 0.40f, false,
        new ClipKey(0.00f, 0.00f, 0f, Saddle),
        new ClipKey(0.20f, 0.20f, 0f, Dive),
        new ClipKey(0.40f, 0.42f, 0f, Tuck.Turned(112f, 14f)),
        new ClipKey(0.62f, 0.66f, 0f, Tuck.Turned(222f, 12f)),
        new ClipKey(0.82f, 0.86f, 0f, Tuck.Turned(318f, 4f)),
        new ClipKey(0.98f, 0.96f, 0f, RiseFromRoll.Turned(382f)),
        new ClipKey(1.26f, 1.00f, 0f, Stand.Turned(360f)),
        new ClipKey(1.36f, 1.00f, 0f, Stand.Turned(360f)));

    /// <summary>Getting off at a gallop: thrown, two bouncing turns out of control, flat on the back.</summary>
    public static readonly DismountClip Tumble = new(
        "tumble", 0.36f, true,
        new ClipKey(0.00f, 0.00f, 0.00f, Saddle),
        new ClipKey(0.18f, 0.13f, 0.00f, Thrown),
        new ClipKey(0.36f, 0.27f, 0.00f, Crumple.Turned(128f, 20f, 25f)),
        new ClipKey(0.56f, 0.44f, 0.06f, Crumple.Turned(238f, 24f, 50f)),
        new ClipKey(0.70f, 0.56f, 0.22f, Flail.Turned(318f, 10f, 120f)),
        new ClipKey(0.86f, 0.69f, 0.10f, Flail.Turned(412f, -16f, 215f)),
        new ClipKey(1.00f, 0.79f, 0.00f, Crumple.Turned(500f, -18f, 290f)),
        new ClipKey(1.20f, 0.90f, 0.03f, Crumple.Turned(585f, -8f, 345f)),
        new ClipKey(1.42f, 0.97f, 0.00f, OnBack.Turned(630f, 0f, 360f)),
        new ClipKey(1.75f, 1.00f, 0.00f, OnBack.Turned(630f, 0f, 360f)));
}
