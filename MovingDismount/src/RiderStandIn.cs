using System;
using System.Collections.Generic;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.View;

namespace MovingDismount;

/// <summary>
/// A copy of the player's body and weapons that is posed bone by bone while the player's own body is hidden.
/// Posing needs the engine's scripted skeleton callback, which cannot be switched off again and stops the game from
/// moving the sheathed weapons of the body it is switched on for. So it is only ever switched on for this copy.
/// </summary>
internal sealed class RiderStandIn
{
    private const int RemoveReason = 80;
    private const float HolsterMatch = 0.03f;

    private static readonly HumanBone[] PartBones =
    {
        HumanBone.Abdomen, HumanBone.ThighL, HumanBone.CalfL, HumanBone.FootL,
        HumanBone.ThighR, HumanBone.CalfR, HumanBone.FootR,
        HumanBone.Spine1, HumanBone.Spine2, HumanBone.Thorax, HumanBone.Neck, HumanBone.Head,
        HumanBone.UpperarmL, HumanBone.ForearmL, HumanBone.HandL,
        HumanBone.UpperarmR, HumanBone.ForearmR, HumanBone.HandR,
    };

    private sealed class Prop
    {
        public GameEntity Entity = null!;
        public int Bone;
        public MatrixFrame Local;
    }

    private readonly List<Prop> _props = new();
    private AgentVisuals? _visuals;
    private MovingDismountPoseHook? _hook;
    private Skeleton? _skeleton;
    private float _scale = 1f;
    private bool _holdBase;

    private Quat[] _restRotation = Array.Empty<Quat>();
    private V3[] _restOffset = Array.Empty<V3>();
    private Quat[] _animated = Array.Empty<Quat>();
    private Quat[] _local = Array.Empty<Quat>();
    private Quat[] _rotation = Array.Empty<Quat>();
    private V3[] _position = Array.Empty<V3>();
    private V3 _basePelvis;
    private int _mainItemBone;
    private int _offItemBone;

    public RiderRig Rig { get; private set; } = null!;

    public float Scale => _scale;

    /// <summary>How often the engine has asked for the pose. Zero means that it never will.</summary>
    public int Posed { get; private set; }

    /// <summary>Where a rider's weapons hang. Has to be read while the rider's own animation is running normally.</summary>
    public static List<(MetaMesh Mesh, int Bone, MatrixFrame Local)> ReadWeapons(Agent rider)
    {
        List<(MetaMesh, int, MatrixFrame)> weapons = new();
        Skeleton skeleton = rider.AgentVisuals.GetSkeleton();
        MatrixFrame body = rider.AgentVisuals.GetGlobalFrame();
        EquipmentIndex main = rider.GetPrimaryWieldedItemIndex();
        EquipmentIndex off = rider.GetOffhandWieldedItemIndex();
        for (EquipmentIndex slot = EquipmentIndex.WeaponItemBeginSlot; slot < EquipmentIndex.NumAllWeaponSlots; slot++)
        {
            ItemObject? item = rider.Equipment[slot].Item;
            WeakGameEntity entity = item == null ? default : rider.GetWeaponEntityFromEquipmentSlot(slot);
            if (item == null || !entity.IsValid)
            {
                continue;
            }

            int bone;
            MatrixFrame local;
            MetaMesh? sheath = null;
            if (slot == main || slot == off)
            {
                // A held weapon hangs straight on the hand.
                bone = slot == main ? rider.Monster.MainHandItemBoneIndex : rider.Monster.OffHandItemBoneIndex;
                local = MatrixFrame.Identity;
            }
            else
            {
                MatrixFrame hung = body.TransformToLocalNonOrthogonal(entity.GetGlobalFrame());
                bone = FindHolsterBone(rider, skeleton, item, hung, out float miss);
                local = skeleton.GetBoneEntitialFrame((sbyte)bone).TransformToLocalNonOrthogonal(hung);
                sheath = SheathOf(item);
                DismountLog.Debug($"  {slot} {item.StringId}: bone {bone}, holster off by {miss:0.000}, sheath {sheath != null}");
            }

            if (sheath != null)
            {
                sheath.Frame = MatrixFrame.Identity;
                weapons.Add((sheath, bone, local));
                continue;
            }

            for (int i = 0; i < entity.MultiMeshComponentCount; i++)
            {
                MetaMesh source = entity.GetMetaMesh(i);
                if (source == null || (i > 0 && item.PrimaryWeapon != null && item.PrimaryWeapon.IsConsumable))
                {
                    continue; // the further looks of ammunition are for when it flies
                }

                MetaMesh copy = source.CreateCopy();
                copy.Frame = source.Frame;
                weapons.Add((copy, bone, local));
            }
        }

        return weapons;
    }

    /// <summary>Builds the copy, still invisible. Returns null when something it needs is missing.</summary>
    public static RiderStandIn? Create(
        Agent rider,
        MatrixFrame frame,
        ActionIndexCache baseAction,
        bool holdBase,
        List<(MetaMesh Mesh, int Bone, MatrixFrame Local)> weapons)
    {
        RiderStandIn standIn = new() { _holdBase = holdBase, _scale = rider.AgentScale };
        try
        {
            if (standIn.Build(rider, frame, baseAction, weapons))
            {
                return standIn;
            }
        }
        catch (Exception ex)
        {
            DismountLog.Error("stand-in", ex);
        }

        standIn.Remove();
        return null;
    }

    public void SetVisible(bool visible)
    {
        _visuals?.SetVisible(visible);
        foreach (Prop prop in _props)
        {
            prop.Entity.SetVisibilityExcludeParents(visible);
        }
    }

    /// <summary>
    /// Shows the pose last solved by <see cref="Rig"/> with the pelvis at the given place. A weight below one mixes in
    /// the body's own animation, standing at <paramref name="home"/>.
    /// </summary>
    public void Show(Vec3 pelvis, Vec2 forward, float weight, Vec3 home, float dt)
    {
        int count = Rig.BoneCount;
        for (int bone = 0; bone < count; bone++)
        {
            int parent = Rig.ParentOf(bone);
            Quat animated = parent < 0 ? _animated[bone] : _animated[parent].Inverse * _animated[bone];
            _local[bone] = IsGrip(bone) ? animated : Quat.Slerp(animated, Rig.LocalRotation(bone), weight);
            _rotation[bone] = parent < 0 ? _local[bone] : _rotation[parent] * _local[bone];
            _position[bone] = parent < 0 ? _basePelvis : _position[parent] + _rotation[parent].Rotate(_restOffset[bone]);
        }

        MatrixFrame frame = MatrixFrame.Identity;
        frame.rotation = new Mat3(forward.y, -forward.x, 0f, forward.x, forward.y, 0f, 0f, 0f, 1f);
        frame.rotation.ApplyScaleLocal(_scale);
        frame.origin = Vec3.Zero;
        frame.origin = pelvis - frame.TransformToParent(ToVec3(_basePelvis));
        frame.origin = home + ((frame.origin - home) * weight);

        GameEntity entity = _visuals!.GetEntity();
        entity.SetGlobalFrame(frame);
        if (_holdBase)
        {
            _skeleton!.SetAnimationParameterAtChannel(0, 0f);
        }

        _visuals.Tick(null, dt);
        foreach (Prop prop in _props)
        {
            MatrixFrame bone = new(ToMat3(_rotation[prop.Bone]), ToVec3(_position[prop.Bone]));
            MatrixFrame place = frame.TransformToParent(bone.TransformToParent(prop.Local));
            prop.Entity.SetGlobalFrame(place);
        }
    }

    public void Remove()
    {
        Abandon();
        foreach (Prop prop in _props)
        {
            prop.Entity.Remove(RemoveReason);
        }

        _props.Clear();
        AgentVisuals? visuals = _visuals;
        _visuals = null;
        _skeleton = null;
        if (visuals != null)
        {
            visuals.SetVisible(false);
            visuals.Reset();
        }
    }

    /// <summary>Stops posing without touching the scene, for when the mission is going away.</summary>
    public void Abandon()
    {
        if (_hook != null)
        {
            _hook.Pose = null;
            _hook = null;
        }
    }

    private bool Build(
        Agent rider,
        MatrixFrame frame,
        ActionIndexCache baseAction,
        List<(MetaMesh Mesh, int Bone, MatrixFrame Local)> weapons)
    {
        Scene scene = rider.Mission.Scene;
        AgentVisualsData data = new AgentVisualsData()
            .UseMorphAnims(true)
            .Equipment(rider.SpawnEquipment.Clone(true))
            .BodyProperties(rider.BodyPropertiesValue)
            .Race(rider.Character?.Race ?? 0)
            .SkeletonType(rider.IsFemale ? SkeletonType.Female : SkeletonType.Male)
            .Monster(rider.Monster)
            .ActionSet(rider.ActionSet)
            .ActionCode(baseAction)
            .ClothColor1(rider.ClothingColor1)
            .ClothColor2(rider.ClothingColor2)
            .Banner(rider.Origin?.Banner)
            .Scale(_scale)
            .Frame(frame)
            .Scene(scene)
            .PrepareImmediately(true);
        _visuals = AgentVisuals.Create(data, "moving_dismount_rider", false, false, false);
        _visuals.SetVisible(false);
        _visuals.SetAgentLodZeroOrMax(true);
        _skeleton = _visuals.GetVisuals().GetSkeleton();
        if (_skeleton == null || !BuildRig(rider, _skeleton))
        {
            DismountLog.Debug("the player's skeleton is not one that can be posed");
            return false;
        }

        GameEntity entity = _visuals.GetEntity();
        entity.CreateAndAddScriptComponent(nameof(MovingDismountPoseHook), true);
        _hook = entity.GetFirstScriptOfType<MovingDismountPoseHook>();
        if (_hook == null)
        {
            DismountLog.Debug("the engine did not create the pose hook");
            return false;
        }

        _hook.Pose = OnPose;
        _skeleton.EnableScriptDrivenPostIntegrateCallback();

        foreach ((MetaMesh mesh, int bone, MatrixFrame local) in weapons)
        {
            if (bone >= Rig.BoneCount)
            {
                continue;
            }

            for (int i = 0; i < mesh.MeshCount; i++)
            {
                mesh.GetMeshAtIndex(i).SetVisibilityMask(VisibilityMaskFlags.DefaultDynamic);
            }

            GameEntity prop = GameEntity.CreateEmptyDynamic(scene, false);
            _props.Add(new Prop { Entity = prop, Bone = bone, Local = local });
            prop.AddMultiMesh(mesh);
            prop.SetVisibilityExcludeParents(false);
        }

        return true;
    }

    private bool BuildRig(Agent rider, Skeleton skeleton)
    {
        int[] parts = new int[PartBones.Length];
        _mainItemBone = rider.Monster.MainHandItemBoneIndex;
        _offItemBone = rider.Monster.OffHandItemBoneIndex;
        int count = Math.Max(_mainItemBone, _offItemBone) + 1;
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = rider.AgentVisuals.GetRealBoneIndex(PartBones[i]);
            if (parts[i] < 0)
            {
                return false;
            }

            count = Math.Max(count, parts[i] + 1);
        }

        if (parts[0] != 0 || count > skeleton.GetBoneCount())
        {
            return false;
        }

        int[] parents = new int[count];
        V3[] positions = new V3[count];
        _restRotation = new Quat[count];
        _restOffset = new V3[count];
        for (int bone = 0; bone < count; bone++)
        {
            int parent = skeleton.GetParentBoneIndex((sbyte)bone);
            if ((bone == 0) != (parent < 0) || parent >= bone)
            {
                return false;
            }

            MatrixFrame rest = skeleton.GetBoneEntitialRestFrame((sbyte)bone, false);
            parents[bone] = parent;
            positions[bone] = new V3(rest.origin.x, rest.origin.y, rest.origin.z);
            _restRotation[bone] = ToQuat(rest.rotation);
            if (parent >= 0)
            {
                _restOffset[bone] = _restRotation[parent].Inverse.Rotate(positions[bone] - positions[parent]);
            }
        }

        Rig = new RiderRig(parents, positions, _restRotation, parts);
        _animated = (Quat[])_restRotation.Clone();
        _local = (Quat[])_restRotation.Clone();
        _rotation = (Quat[])_restRotation.Clone();
        _position = new V3[count];
        _basePelvis = positions[0];
        DismountLog.Debug($"  skeleton: {count} bones, pelvis at {Rig.RestPelvisHeight:0.00}, scale {_scale:0.00}");
        return Rig.RestPelvisHeight > 0.5f;
    }

    // Called by the engine between working out the animation and drawing it.
    private bool OnPose(AnimResult result)
    {
        Skeleton? skeleton = _skeleton;
        if (skeleton == null)
        {
            return false;
        }

        for (int bone = 0; bone < _animated.Length; bone++)
        {
            Transformation animated = result.GetEntitialOutTransform((sbyte)bone, skeleton);
            _animated[bone] = ToQuat(animated.Rotation);
            if (bone == 0)
            {
                _basePelvis = new V3(animated.Origin.x, animated.Origin.y, animated.Origin.z);
            }
        }

        for (int bone = 0; bone < _local.Length; bone++)
        {
            if (!IsGrip(bone))
            {
                result.SetOutQuat((sbyte)bone, ToMat3(_local[bone]), skeleton);
            }
        }

        Posed++;
        return true;
    }

    private bool IsGrip(int bone) => bone == _mainItemBone || bone == _offItemBone;

    // The game hangs a sheathed weapon at one of the item's holsters on one of the bones. Find the pair that fits.
    private static int FindHolsterBone(Agent rider, Skeleton skeleton, ItemObject item, MatrixFrame hung, out float miss)
    {
        int best = -1;
        miss = float.MaxValue;
        int bones = Math.Min((int)skeleton.GetBoneCount(), 28);
        foreach (string? name in item.ItemHolsters ?? Array.Empty<string>())
        {
            int holster = string.IsNullOrEmpty(name) ? -1 : MBItem.GetItemHolsterIndex(name);
            if (holster < 0)
            {
                continue;
            }

            Vec3 offset = MBItem.GetHolsterFrameByIndex(holster).origin;
            for (int bone = 0; bone < bones; bone++)
            {
                float distance = skeleton.GetBoneEntitialFrame((sbyte)bone).TransformToParent(offset).Distance(hung.origin);
                if (distance < miss)
                {
                    miss = distance;
                    best = bone;
                }
            }
        }

        if (best >= 0 && miss <= HolsterMatch)
        {
            return best;
        }

        // No match: the hips or the back, whichever is closer.
        int back = Math.Max(0, (int)rider.AgentVisuals.GetRealBoneIndex(HumanBone.Thorax));
        return skeleton.GetBoneEntitialFrame(0).origin.Distance(hung.origin) <
               skeleton.GetBoneEntitialFrame((sbyte)back).origin.Distance(hung.origin)
            ? 0
            : back;
    }

    // Quivers, scabbards and bundles are a look of their own, which the weapon's entity does not carry.
    private static MetaMesh? SheathOf(ItemObject item)
    {
        bool hasSheath = item.WeaponDesign != null || !string.IsNullOrEmpty(item.HolsterWithWeaponMeshName);
        return hasSheath ? item.GetHolsterWithWeaponMeshCopy(false) : null;
    }

    private static Vec3 ToVec3(V3 v) => new(v.X, v.Y, v.Z);

    private static Quat ToQuat(Mat3 m) => Quat.FromAxes(
        new V3(m.s.x, m.s.y, m.s.z),
        new V3(m.f.x, m.f.y, m.f.z),
        new V3(m.u.x, m.u.y, m.u.z));

    private static Mat3 ToMat3(Quat q)
    {
        V3 s = q.Rotate(V3.Right);
        V3 f = q.Rotate(V3.Forward);
        V3 u = q.Rotate(V3.Up);
        return new Mat3(s.X, s.Y, s.Z, f.X, f.Y, f.Z, u.X, u.Y, u.Z);
    }
}
