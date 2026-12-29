using System;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace MovingDismount;

/// <summary>
/// Plays a <see cref="DismountClip"/> on the player's own agent.
/// The engine lets a mod replace bone rotations but not the height of the pelvis, so the game's knockdown animation runs
/// underneath: it goes from standing to lying, and the animator holds it at the moment whose pelvis height fits the clip.
/// </summary>
internal sealed class DismountAnimator
{
    private const float SideStep = 1.15f;
    private const float FadeOut = 0.15f;
    private const float RiseFade = 0.25f;
    private const float LastFallProgress = 0.95f;
    private const int FallSamples = 48;

    private static readonly HumanBone[] PartBones =
    {
        HumanBone.Abdomen, HumanBone.ThighL, HumanBone.CalfL, HumanBone.FootL,
        HumanBone.ThighR, HumanBone.CalfR, HumanBone.FootR,
        HumanBone.Spine1, HumanBone.Spine2, HumanBone.Thorax, HumanBone.Neck, HumanBone.Head,
        HumanBone.UpperarmL, HumanBone.ForearmL, HumanBone.HandL,
        HumanBone.UpperarmR, HumanBone.ForearmR, HumanBone.HandR,
    };

    private static readonly ActionIndexCache FallAction = ActionIndexCache.Create("act_strike_fall_back_back_rise");
    private static readonly ActionIndexCache RiseAction = ActionIndexCache.Create("act_strike_fall_back_back_rise_continue");

    private readonly V3[] _fallPelvis = new V3[FallSamples];

    private Agent? _agent;
    private DismountClip? _clip;
    private MovingDismountPoseHook? _hook;
    private Skeleton? _skeleton;
    private RiderRig? _rig;
    private Action? _onLand;

    private Vec3 _start;
    private Vec2 _direction;
    private Vec2 _path;
    private float _startTime;
    private float _distance;
    private float _seatHeight;
    private float _landHeight;
    private float _ground;
    private bool _blocked;
    private bool _landed;
    private bool _rising;
    private float _risePelvisX;
    private float _risePelvisY;
    private float _riseYaw;

    // Written by Tick, read by the engine's callback on the same thread.
    private float _weight;
    private Quat _facing = Quat.Identity;
    private Quat[] _animated = Array.Empty<Quat>();
    private Quat[] _drawn = Array.Empty<Quat>();
    private int _mainItemBone;
    private int _offItemBone;
    private MatrixFrame _mainItemFrame;
    private MatrixFrame _offItemFrame;
    private WeakGameEntity _mainItem;
    private WeakGameEntity _offItem;
    private int _posed;

    public bool IsPlaying => _clip != null;

    /// <summary>The last clip ended in one of the game's own animations: getting up, or being hit.</summary>
    public bool GameTookOver { get; private set; }

    /// <summary>Height of the rider's pelvis above the ground, while still in the saddle.</summary>
    public static float MeasureSeatHeight(Agent rider)
    {
        MatrixFrame body = rider.AgentVisuals.GetGlobalFrame();
        Vec3 pelvis = body.TransformToParent(rider.AgentVisuals.GetSkeleton().GetBoneEntitialFrame(0).origin);
        return MBMath.ClampFloat(pelvis.z - GroundAt(rider.Position, rider.Position.z), 1.1f, 2.2f);
    }

    /// <summary>Starts a clip for a rider who has just been taken off the horse. False when it cannot be played.</summary>
    public bool TryStart(Agent agent, DismountClip clip, Vec2 direction, float distance, float seatHeight, Action onLand)
    {
        try
        {
            float ground = GroundAt(agent.Position, agent.Position.z);
            if (Mission.Current.GetWaterLevelAtPosition(agent.Position.AsVec2, false) - ground > 0.6f ||
                !Prepare(agent, clip))
            {
                return false;
            }

            _agent = agent;
            _clip = clip;
            _onLand = onLand;
            _start = agent.Position;
            _path = agent.Position.AsVec2;
            _ground = ground;
            _direction = direction;
            _distance = distance;
            _seatHeight = seatHeight;
            _startTime = Mission.Current.CurrentTime;
            _blocked = false;
            _landed = false;
            _rising = false;
            GameTookOver = false;
            _weight = 1f;
            _posed = 0;

            _landHeight = _rig!.Solve(clip.Sample(clip.LandTime, out _, out float bounce)) + bounce;

            ActionIndexCache none = ActionIndexCache.act_none;
            agent.SetActionChannel(1, none, true);
            PlayFall(agent);
            _hook!.Pose = OnPose;
            DismountLog.Debug($"start '{clip.Name}' distance={distance:0.0} seat={seatHeight:0.00}");
            Tick();
            return IsPlaying;
        }
        catch (Exception ex)
        {
            DismountLog.Error("start", ex);
            Stop();
            return false;
        }
    }

    /// <summary>Moves the clip on by a frame. Returns true while the clip owns the player.</summary>
    public bool Tick()
    {
        if (_clip == null)
        {
            return false;
        }

        try
        {
            return Advance();
        }
        catch (Exception ex)
        {
            DismountLog.Error("tick", ex);
            Stop();
            return false;
        }
    }

    /// <summary>Forgets the clip without touching the agent, for when the mission is going away.</summary>
    public void Abandon()
    {
        if (_hook != null)
        {
            _hook.Pose = null;
        }

        _clip = null;
        _agent = null;
        _hook = null;
        _skeleton = null;
        _onLand = null;
        _mainItem = default;
        _offItem = default;
    }

    /// <summary>Gives the body back to the game at once.</summary>
    public void Stop()
    {
        if (_hook != null)
        {
            _hook.Pose = null;
        }

        try
        {
            if (_agent != null && _agent.IsActive())
            {
                ResetItem(ref _mainItem);
                ResetItem(ref _offItem);
            }
        }
        catch (Exception ex)
        {
            DismountLog.Error("stop", ex);
        }

        if (_clip != null)
        {
            DismountLog.Debug($"end '{_clip.Name}', posed {_posed} frames");
        }

        Action? onLand = _landed ? null : _onLand;
        bool alive = _agent != null && _agent.IsActive();
        _mainItem = default;
        _offItem = default;
        _onLand = null;
        _clip = null;
        _agent = null;
        _hook = null;
        _skeleton = null;
        _landed = true;
        if (alive)
        {
            // Being interrupted in the air does not cancel the fall.
            onLand?.Invoke();
        }
    }

    private bool Advance()
    {
        Agent agent = _agent!;
        DismountClip clip = _clip!;
        if (!agent.IsActive() || agent.MountAgent != null || !ReferenceEquals(agent, Agent.Main))
        {
            Stop();
            return false;
        }

        float time = Mission.Current.CurrentTime - _startTime;
        if (_rising)
        {
            _weight = 1f - MBMath.ClampFloat((time - clip.Duration) / RiseFade, 0f, 1f);
            UpdateFacing(agent);
            PlaceItems(agent);
            if (_weight <= 0f)
            {
                Stop();
                return false;
            }

            return true;
        }

        if (!HoldFall(agent))
        {
            GameTookOver = true;
            Stop();
            return false;
        }

        if (time >= clip.Duration)
        {
            if (!clip.EndsOnBack)
            {
                Stop();
                return false;
            }

            StartRise(agent);
            return true;
        }

        RiderPose pose = clip.Sample(time, out float travel, out float bounce);
        if (clip.EndsOnBack)
        {
            pose.Yaw += _riseYaw * Smooth(time / clip.Duration);
        }

        float height = _rig!.Solve(pose) + bounce;
        if (time < clip.LandTime)
        {
            float u = time / clip.LandTime;
            float air = _seatHeight + ((_landHeight - _seatHeight) * u * u) + (0.48f * u * (1f - u));
            height = Math.Max(height, air);
        }

        MoveAlong(agent, travel);
        float progress = FallProgressFor(height, out V3 pelvis);
        agent.SetCurrentActionProgress(0, progress);
        Place(agent, pelvis.X, pelvis.Y, Math.Max(0f, height - pelvis.Z));
        UpdateFacing(agent);
        PlaceItems(agent);

        _weight = clip.EndsOnBack ? 1f : MBMath.ClampFloat((clip.Duration - time) / FadeOut, 0f, 1f);

        if (!_landed && time >= clip.LandTime)
        {
            _landed = true;
            _onLand?.Invoke();
        }

        return true;
    }

    // Keeps the knockdown animation in place. False when the player was hit and the game took over.
    private static bool HoldFall(Agent agent)
    {
        if (agent.GetCurrentAction(0) == FallAction)
        {
            return true;
        }

        Agent.ActionCodeType type = agent.GetCurrentActionType(0);
        if (type >= Agent.ActionCodeType.StrikeBegin && type < Agent.ActionCodeType.Count)
        {
            return false;
        }

        PlayFall(agent);
        return true;
    }

    private static void PlayFall(Agent agent) =>
        agent.SetActionChannel(
            0,
            FallAction,
            true,
            AnimFlags.anf_disable_auto_increment_progress | AnimFlags.anf_disable_foot_ik | AnimFlags.anf_disable_hand_ik,
            0f,
            1f,
            0f);

    private void StartRise(Agent agent)
    {
        _rising = true;
        GameTookOver = true;
        Place(agent, _risePelvisX, _risePelvisY, 0f);
        agent.SetActionChannel(0, RiseAction, true, 0, 0f, 1f, 0f);
        UpdateFacing(agent);
    }

    // Forward along the ride and a step to the left of the horse, stopping at walls, drops and the battle's edge.
    private void MoveAlong(Agent agent, float travel)
    {
        if (_blocked)
        {
            return;
        }

        Vec2 left = new(-_direction.y, _direction.x);
        Vec2 target = _start.AsVec2 +
                      (_direction * (_distance * travel)) +
                      (left * (SideStep * Smooth(travel / 0.4f)));
        Vec2 step = target - _path;
        float length = step.Length;
        if (length < 0.001f)
        {
            return;
        }

        Scene scene = agent.Mission.Scene;
        Vec2 ahead = target + (step * (0.35f / length));
        Vec3 from = new(_path.x, _path.y, _ground + 0.7f);
        Vec3 to = new(ahead.x, ahead.y, _ground + 0.7f);
        float ground = GroundAt(new Vec3(target.x, target.y, _ground), _ground);
        if (scene.RayCastForClosestEntityOrTerrain(from, to, out float _, 0.1f, BodyFlags.CommonCollisionExcludeFlagsForAgent) ||
            Math.Abs(ground - _ground) > 0.5f + length ||
            !agent.Mission.IsPositionInsideBoundaries(target))
        {
            _blocked = true;
            return;
        }

        _path = target;
        _ground = ground;
    }

    // Puts the agent where its animated pelvis, not its feet, ends up on the path.
    private void Place(Agent agent, float pelvisX, float pelvisY, float lift)
    {
        Vec2 forward = _direction;
        Vec2 right = new(forward.y, -forward.x);
        Vec2 position = _path - (right * pelvisX) - (forward * pelvisY);
        agent.TeleportToPosition(new Vec3(position.x, position.y, _ground + lift));
        agent.SetMovementDirection(_direction);
        agent.MovementInputVector = Vec2.Zero;
    }

    // The body follows the ride even while the camera makes the agent look elsewhere.
    private void UpdateFacing(Agent agent)
    {
        Vec2 shown = agent.AgentVisuals.GetGlobalFrame().rotation.f.AsVec2;
        double angle = Math.Atan2(_direction.y, _direction.x) - Math.Atan2(shown.y, shown.x);
        _facing = Quat.FromAxis(V3.Up, (float)(angle * 180.0 / Math.PI));
    }

    private bool OnPose(AnimResult result)
    {
        Skeleton? skeleton = _skeleton;
        RiderRig? rig = _rig;
        if (skeleton == null || rig == null || _weight <= 0f)
        {
            return false;
        }

        MatrixFrame mainBefore = result.GetEntitialOutTransform((sbyte)_mainItemBone, skeleton).AsMatrixFrame;
        MatrixFrame offBefore = result.GetEntitialOutTransform((sbyte)_offItemBone, skeleton).AsMatrixFrame;
        int count = rig.BoneCount;
        for (int bone = 0; bone < count; bone++)
        {
            _animated[bone] = ToQuat(result.GetEntitialOutTransform((sbyte)bone, skeleton).Rotation);
        }

        for (int bone = 0; bone < count; bone++)
        {
            int parent = rig.ParentOf(bone);
            Quat animated = parent < 0 ? _animated[bone] : _animated[parent].Inverse * _animated[bone];
            Quat wanted = parent < 0 ? _facing * rig.LocalRotation(bone) : rig.LocalRotation(bone);
            _drawn[bone] = Quat.Slerp(animated, wanted, _weight);
        }

        for (int bone = 0; bone < count; bone++)
        {
            // The grip stays as the game animates it.
            if (bone != _mainItemBone && bone != _offItemBone)
            {
                result.SetOutQuat((sbyte)bone, ToMat3(_drawn[bone]), skeleton);
            }
        }

        _mainItemFrame = Moved(mainBefore, result.GetEntitialOutTransform((sbyte)_mainItemBone, skeleton).AsMatrixFrame);
        _offItemFrame = Moved(offBefore, result.GetEntitialOutTransform((sbyte)_offItemBone, skeleton).AsMatrixFrame);
        _posed++;
        return true;
    }

    // The game hangs held weapons on the hands of its own animation, so they are carried over to the posed hands.
    private void PlaceItems(Agent agent)
    {
        if (_posed == 0)
        {
            return;
        }

        PlaceItem(agent, agent.GetPrimaryWieldedItemIndex(), ref _mainItem, _mainItemFrame);
        PlaceItem(agent, agent.GetOffhandWieldedItemIndex(), ref _offItem, _offItemFrame);
    }

    private static void PlaceItem(Agent agent, EquipmentIndex slot, ref WeakGameEntity held, MatrixFrame frame)
    {
        WeakGameEntity item = slot == EquipmentIndex.None ? default : agent.GetWeaponEntityFromEquipmentSlot(slot);
        if (held.IsValid && held.Pointer != item.Pointer)
        {
            ResetItem(ref held);
        }

        if (item.IsValid)
        {
            item.SetLocalFrame(ref frame, false);
            held = item;
        }
    }

    private static void ResetItem(ref WeakGameEntity item)
    {
        if (item.IsValid)
        {
            MatrixFrame identity = MatrixFrame.Identity;
            item.SetLocalFrame(ref identity, false);
        }

        item = default;
    }

    private bool Prepare(Agent agent, DismountClip clip)
    {
        MBActionSet actions = agent.ActionSet;
        if (!MBActionSet.CheckActionAnimationClipExists(actions, FallAction) ||
            (clip.EndsOnBack && !MBActionSet.CheckActionAnimationClipExists(actions, RiseAction)))
        {
            DismountLog.Debug("the knockdown animation is missing from the player's action set");
            return false;
        }

        int fall = MBActionSet.GetAnimationIndexOfAction(actions, FallAction);
        float lowest = float.MaxValue;
        for (int i = 0; i < FallSamples; i++)
        {
            Vec3 pelvis = agent.GetBoneEntitialFrameAtAnimationProgress(0, fall, ProgressOf(i)).origin;
            _fallPelvis[i] = new V3(pelvis.x, pelvis.y, pelvis.z);
            lowest = Math.Min(lowest, pelvis.z);
        }

        DismountLog.Debug($"knockdown pelvis height {_fallPelvis[0].Z:0.00} to {lowest:0.00}");
        if (!(_fallPelvis[0].Z > 0.7f && lowest < 0.4f))
        {
            return false;
        }

        if (clip.EndsOnBack)
        {
            int rise = MBActionSet.GetAnimationIndexOfAction(actions, RiseAction);
            Vec3 pelvis = agent.GetBoneEntitialFrameAtAnimationProgress(0, rise, 0f).origin;
            Vec3 head = agent.GetBoneEntitialFrameAtAnimationProgress(
                agent.AgentVisuals.GetRealBoneIndex(HumanBone.Head), rise, 0f).origin;
            Vec2 lying = head.AsVec2 - pelvis.AsVec2;
            _risePelvisX = pelvis.x;
            _risePelvisY = pelvis.y;

            // The tumble ends with the head pointing backwards; turn it to where the get-up has the head.
            double yaw = lying.Length < 0.1f ? 0.0 : Math.Atan2(-lying.x, lying.y) - Math.PI;
            _riseYaw = (float)(Math.IEEERemainder(yaw, 2.0 * Math.PI) * 180.0 / Math.PI);
        }

        return BuildRig(agent) && AttachHook(agent);
    }

    private bool BuildRig(Agent agent)
    {
        Skeleton skeleton = agent.AgentVisuals.GetSkeleton();
        int count = 0;
        int[] parts = new int[PartBones.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = agent.AgentVisuals.GetRealBoneIndex(PartBones[i]);
            if (parts[i] < 0)
            {
                return false;
            }

            count = Math.Max(count, parts[i] + 1);
        }

        _mainItemBone = agent.Monster.MainHandItemBoneIndex;
        _offItemBone = agent.Monster.OffHandItemBoneIndex;
        if (parts[0] != 0 || _mainItemBone < 0 || _offItemBone < 0)
        {
            return false;
        }

        int[] parents = new int[count];
        V3[] positions = new V3[count];
        Quat[] rotations = new Quat[count];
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
            rotations[bone] = ToQuat(rest.rotation);
        }

        _skeleton = skeleton;
        _rig = new RiderRig(parents, positions, rotations, parts);
        _animated = new Quat[count];
        _drawn = new Quat[count];
        DismountLog.Debug($"rider skeleton: {count} bones, pelvis at {_rig.RestPelvisHeight:0.00}");
        return _rig.RestPelvisHeight > 0.5f;
    }

    private bool AttachHook(Agent agent)
    {
        GameEntity entity = agent.AgentVisuals.GetEntity();
        MovingDismountPoseHook? hook = entity.GetFirstScriptOfType<MovingDismountPoseHook>();
        if (hook == null)
        {
            entity.CreateAndAddScriptComponent(nameof(MovingDismountPoseHook), true);
            hook = entity.GetFirstScriptOfType<MovingDismountPoseHook>();
        }

        if (hook == null)
        {
            DismountLog.Debug("the engine did not create the pose hook");
            return false;
        }

        _skeleton!.EnableScriptDrivenPostIntegrateCallback();
        _hook = hook;
        return true;
    }

    // The first moment of the knockdown at which the pelvis is as low as asked for.
    private float FallProgressFor(float height, out V3 pelvis)
    {
        for (int i = 1; i < FallSamples; i++)
        {
            V3 a = _fallPelvis[i - 1];
            V3 b = _fallPelvis[i];
            if (b.Z > height)
            {
                continue;
            }

            float t = a.Z - b.Z > 1e-4f ? MBMath.ClampFloat((a.Z - height) / (a.Z - b.Z), 0f, 1f) : 0f;
            pelvis = a + ((b - a) * t);
            return ProgressOf(i - 1) + ((ProgressOf(i) - ProgressOf(i - 1)) * t);
        }

        int lowest = 0;
        for (int i = 1; i < FallSamples; i++)
        {
            if (_fallPelvis[i].Z < _fallPelvis[lowest].Z)
            {
                lowest = i;
            }
        }

        pelvis = _fallPelvis[lowest];
        return ProgressOf(lowest);
    }

    private static float ProgressOf(int sample) => LastFallProgress * sample / (FallSamples - 1);

    private static float GroundAt(Vec3 position, float fallback)
    {
        float ground = Mission.Current.Scene.GetGroundHeightAtPosition(
            new Vec3(position.x, position.y, position.z + 1f),
            BodyFlags.CommonCollisionExcludeFlagsForAgent);
        return ground > -1000f && ground < 10000f ? ground : fallback;
    }

    private static float Smooth(float t)
    {
        t = MBMath.ClampFloat(t, 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    // The change that carries one frame onto the other.
    private static MatrixFrame Moved(MatrixFrame before, MatrixFrame after)
    {
        Quat turn = ToQuat(after.rotation) * ToQuat(before.rotation).Inverse;
        V3 moved = turn.Rotate(new V3(before.origin.x, before.origin.y, before.origin.z));
        return new MatrixFrame(
            ToMat3(turn),
            new Vec3(after.origin.x - moved.X, after.origin.y - moved.Y, after.origin.z - moved.Z));
    }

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
