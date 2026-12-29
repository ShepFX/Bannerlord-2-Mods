using System;

namespace MovingDismount;

/// <summary>
/// The rider's skeleton at rest, and the solver that turns a <see cref="RiderPose"/> into bone rotations.
/// Everything is worked out from the rest pose, so it does not depend on the bones' own axes.
/// </summary>
internal sealed class RiderRig
{
    /// <summary>Bones the animations drive. Bones that are not listed follow their parent.</summary>
    internal enum Part
    {
        Pelvis, ThighL, CalfL, FootL, ThighR, CalfR, FootR,
        Spine1, Spine2, Thorax, Neck, Head,
        UpperArmL, ForearmL, HandL, UpperArmR, ForearmR, HandR,
        Count
    }

    // How far the body reaches around each joint, used to keep it on the ground instead of in it. A hand may sink in
    // a little: it would otherwise prop the whole body up.
    private static readonly float[] Reach =
    {
        0.12f, 0.09f, 0.06f, 0f, 0.09f, 0.06f, 0f,
        0.12f, 0.12f, 0.13f, 0.09f, 0.13f,
        0.07f, 0.02f, -0.06f, 0.07f, 0.02f, -0.06f,
    };

    private readonly int[] _parent;
    private readonly V3[] _restPosition;
    private readonly Quat[] _restRotation;
    private readonly int[] _part;
    private readonly int[] _partOfBone;
    private readonly Quat[] _delta;

    public readonly Quat[] Rotation;
    public readonly V3[] Position;

    /// <summary>Parents must come before their children, with the pelvis as bone 0.</summary>
    public RiderRig(int[] parent, V3[] restPosition, Quat[] restRotation, int[] partBones)
    {
        _parent = parent;
        _restPosition = restPosition;
        _restRotation = restRotation;
        _part = partBones;
        _partOfBone = new int[parent.Length];
        _delta = new Quat[parent.Length];
        Rotation = new Quat[parent.Length];
        Position = new V3[parent.Length];
        for (int i = 0; i < parent.Length; i++)
        {
            _partOfBone[i] = -1;
        }

        for (int i = 0; i < partBones.Length; i++)
        {
            _partOfBone[partBones[i]] = i;
        }
    }

    public int BoneCount => _parent.Length;

    public int ParentOf(int bone) => _parent[bone];

    public float RestPelvisHeight => _restPosition[0].Z;

    /// <summary>
    /// Fills <see cref="Rotation"/> and <see cref="Position"/> (pelvis at the origin) and returns how high the
    /// pelvis has to be for the body to rest exactly on the ground.
    /// </summary>
    public float Solve(in RiderPose pose)
    {
        float lowest = 0f;
        for (int bone = 0; bone < _parent.Length; bone++)
        {
            int parent = _parent[bone];
            Quat inherited = parent < 0 ? Quat.Identity : _delta[parent];
            int part = _partOfBone[bone];
            _delta[bone] = part < 0 ? inherited : inherited * LocalDelta((Part)part, pose);
            Rotation[bone] = _delta[bone] * _restRotation[bone];
            Position[bone] = parent < 0
                ? default
                : Position[parent] + _delta[parent].Rotate(_restPosition[bone] - _restPosition[parent]);

            if (part >= 0)
            {
                // The feet reach exactly as far down as they do at rest, so that a standing pose stands.
                float reach = part == (int)Part.FootL || part == (int)Part.FootR
                    ? Math.Max(0.02f, _restPosition[bone].Z)
                    : Reach[part];
                lowest = Math.Min(lowest, Position[bone].Z - reach);
            }
        }

        return -lowest;
    }

    public Quat LocalRotation(int bone)
    {
        int parent = _parent[bone];
        return parent < 0 ? Rotation[bone] : Rotation[parent].Inverse * Rotation[bone];
    }

    private Quat LocalDelta(Part part, in RiderPose p)
    {
        switch (part)
        {
            case Part.Pelvis:
                return Quat.FromAxis(V3.Up, p.Yaw) *
                       Quat.FromAxis(V3.Right, -p.Pitch) *
                       Quat.FromAxis(V3.Forward, p.Lean) *
                       Quat.FromAxis(V3.Up, p.Twist);
            case Part.Spine1:
            case Part.Spine2:
            case Part.Thorax:
                return Quat.FromAxis(V3.Right, -p.Spine / 3f);
            case Part.Neck:
            case Part.Head:
                return Quat.FromAxis(V3.Right, -p.Neck / 2f);
            case Part.ThighL:
                return Thigh(Part.ThighL, Part.CalfL, p.HipL, -p.SpreadL);
            case Part.ThighR:
                return Thigh(Part.ThighR, Part.CalfR, p.HipR, p.SpreadR);
            case Part.CalfL:
                return Quat.FromAxis(V3.Right, -p.KneeL);
            case Part.CalfR:
                return Quat.FromAxis(V3.Right, -p.KneeR);
            case Part.FootL:
            case Part.FootR:
                return Quat.FromAxis(V3.Right, -p.Toes);
            case Part.UpperArmL:
                return UpperArm(Part.UpperArmL, Part.ForearmL, p.ArmL, -p.ArmOutL);
            case Part.UpperArmR:
                return UpperArm(Part.UpperArmR, Part.ForearmR, p.ArmR, p.ArmOutR);
            case Part.ForearmL:
                return Elbow(Part.ForearmL, Part.HandL, p.ElbowL);
            case Part.ForearmR:
                return Elbow(Part.ForearmR, Part.HandR, p.ElbowR);
            default:
                return Quat.Identity;
        }
    }

    private Quat Thigh(Part from, Part to, float forward, float outward) =>
        Quat.FromAxis(V3.Right, forward) * Quat.FromAxis(V3.Forward, -outward) * Quat.Arc(RestDirection(from, to), V3.Up * -1f);

    private Quat UpperArm(Part from, Part to, float forward, float outward) =>
        Quat.FromAxis(V3.Right, forward) * Quat.FromAxis(V3.Forward, -outward) * Quat.Arc(RestDirection(from, to), V3.Up * -1f);

    private Quat Elbow(Part from, Part to, float bend)
    {
        V3 axis = V3.Cross(RestDirection(from, to), V3.Forward);
        return Quat.FromAxis(axis, bend);
    }

    private V3 RestDirection(Part from, Part to) => _restPosition[_part[(int)to]] - _restPosition[_part[(int)from]];
}
