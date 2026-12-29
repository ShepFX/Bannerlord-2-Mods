using System;
using System.Collections.Generic;
using System.Diagnostics;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace MovingDismount;

/// <summary>What has to be read from the rider while still in the saddle.</summary>
internal sealed class SaddleState
{
    public float SeatHeight = 1.5f;
    public List<(MetaMesh Mesh, int Bone, MatrixFrame Local)> Weapons = new();
}

/// <summary>
/// Plays a <see cref="DismountClip"/>: hides the player, moves them along the ground and shows a
/// <see cref="RiderStandIn"/> doing the animation in their place.
/// </summary>
internal sealed class DismountAnimator
{
    private const float SideStep = 1.15f;
    private const float FadeOut = 0.2f;
    private const float RiseLead = 0.05f;

    private static readonly ActionIndexCache RiseAction = ActionIndexCache.Create("act_strike_fall_back_back_rise_continue");

    private Agent? _agent;
    private DismountClip? _clip;
    private RiderStandIn? _standIn;
    private Action? _onLand;

    private Vec2 _start;
    private Vec2 _direction;
    private Vec2 _path;
    private float _startTime;
    private float _distance;
    private float _seatHeight;
    private float _landHeight;
    private float _ground;
    private int _ticks;
    private bool _blocked;
    private bool _landed;
    private bool _rises;
    private bool _rising;
    private Vec2 _risePelvis;
    private float _riseYaw;
    private bool _wasFirstPerson;

    public bool IsPlaying => _clip != null;

    /// <summary>The last clip ended in one of the game's own animations: getting up, or being hit.</summary>
    public bool GameTookOver { get; private set; }

    public static SaddleState ReadSaddle(Agent rider)
    {
        SaddleState state = new();
        try
        {
            MatrixFrame body = rider.AgentVisuals.GetGlobalFrame();
            Vec3 pelvis = body.TransformToParent(rider.AgentVisuals.GetSkeleton().GetBoneEntitialFrame(0).origin);
            state.SeatHeight = MBMath.ClampFloat(pelvis.z - GroundAt(rider.Position, rider.Position.z), 1.1f, 2.2f);
            state.Weapons = RiderStandIn.ReadWeapons(rider);
        }
        catch (Exception ex)
        {
            DismountLog.Error("saddle", ex);
        }

        return state;
    }

    /// <summary>Starts a clip for a rider who has just been taken off the horse. False when it cannot be played.</summary>
    public bool TryStart(Agent agent, DismountClip clip, Vec2 direction, float distance, SaddleState saddle, Action onLand)
    {
        try
        {
            float ground = GroundAt(agent.Position, agent.Position.z);
            if (Mission.Current.GetWaterLevelAtPosition(agent.Position.AsVec2, false) - ground > 0.6f)
            {
                DismountLog.Debug("no animation in deep water");
                return false;
            }

            _rises = clip.EndsOnBack && ReadRise(agent);
            Stopwatch watch = Stopwatch.StartNew();
            RiderStandIn? standIn = RiderStandIn.Create(
                agent,
                agent.AgentVisuals.GetGlobalFrame(),
                _rises ? RiseAction : ActionIndexCache.act_walk_idle_unarmed,
                _rises,
                saddle.Weapons);
            if (standIn == null)
            {
                return false;
            }

            _agent = agent;
            _clip = clip;
            _standIn = standIn;
            _onLand = onLand;
            _start = agent.Position.AsVec2;
            _path = _start;
            _ground = ground;
            _direction = direction;
            _distance = distance;
            _seatHeight = saddle.SeatHeight;
            _startTime = Mission.Current.CurrentTime;
            _ticks = 0;
            _blocked = false;
            _landed = false;
            _rising = false;
            GameTookOver = false;
            _landHeight = (standIn.Rig.Solve(clip.Sample(clip.LandTime, out _, out float bounce)) + bounce) * standIn.Scale;

            _wasFirstPerson = agent.Mission.CameraIsFirstPerson;
            if (_wasFirstPerson)
            {
                agent.Mission.CameraIsFirstPerson = false;
            }

            ActionIndexCache none = ActionIndexCache.act_none;
            agent.SetActionChannel(0, none, true);
            agent.SetActionChannel(1, none, true);
            agent.SetRenderCheckEnabled(false);
            agent.AgentVisuals.SetVisible(false);
            standIn.SetVisible(true);
            DismountLog.Debug(
                $"start '{clip.Name}' distance={distance:0.0} seat={_seatHeight:0.00} weapons={saddle.Weapons.Count} " +
                $"rises={_rises} firstPerson={_wasFirstPerson} built in {watch.ElapsedMilliseconds} ms");

            // Even if it is cut short at once, the landing has been dealt with by now.
            Tick(0f);
            return true;
        }
        catch (Exception ex)
        {
            DismountLog.Error("start", ex);
            _onLand = null; // the plain slide takes over and lands the player
            Stop();
            return false;
        }
    }

    /// <summary>Moves the clip on by a frame. Returns true while the clip owns the player.</summary>
    public bool Tick(float dt)
    {
        if (_clip == null)
        {
            return false;
        }

        try
        {
            if (Advance(dt))
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            DismountLog.Error("tick", ex);
        }

        Stop();
        return false;
    }

    /// <summary>Forgets the clip without touching the scene, for when the mission is going away.</summary>
    public void Abandon()
    {
        if (_wasFirstPerson && Mission.Current != null)
        {
            Mission.Current.CameraIsFirstPerson = true;
        }

        _wasFirstPerson = false;
        _standIn?.Abandon();
        _standIn = null;
        _clip = null;
        _agent = null;
        _onLand = null;
    }

    /// <summary>Removes the stand-in and shows the player again.</summary>
    public void Stop()
    {
        Agent? agent = _agent;
        RiderStandIn? standIn = _standIn;
        Action? onLand = _landed ? null : _onLand;
        if (_clip != null)
        {
            DismountLog.Debug($"end '{_clip.Name}' after {_ticks} frames, posed {standIn?.Posed}, blocked={_blocked}");
        }

        try
        {
            // The player comes back first, whatever happens to the stand-in.
            if (agent != null && agent.AgentVisuals != null && agent.AgentVisuals.IsValid())
            {
                agent.AgentVisuals.SetVisible(true);
                agent.SetRenderCheckEnabled(true);
            }
        }
        catch (Exception ex)
        {
            DismountLog.Error("show player", ex);
        }

        try
        {
            standIn?.Remove();
        }
        catch (Exception ex)
        {
            DismountLog.Error("remove stand-in", ex);
        }

        _landed = true;
        Abandon();
        if (agent != null && agent.IsActive())
        {
            // Being interrupted in the air does not cancel the fall.
            onLand?.Invoke();
        }
    }

    private bool Advance(float dt)
    {
        Agent agent = _agent!;
        DismountClip clip = _clip!;
        RiderStandIn standIn = _standIn!;
        float time = Mission.Current.CurrentTime - _startTime;
        if (!agent.IsActive() || agent.MountAgent != null || !ReferenceEquals(agent, Agent.Main) || time >= clip.Duration)
        {
            return false;
        }

        if (++_ticks > 5 && standIn.Posed == 0)
        {
            DismountLog.Debug("the engine never asked for the pose");
            return false;
        }

        if (!_rising && WasHit(agent))
        {
            GameTookOver = true;
            return false;
        }

        RiderPose pose = clip.Sample(time, out float travel, out float bounce);
        if (_rises)
        {
            pose.Yaw += _riseYaw * Smooth(time / clip.Duration);
        }

        float height = (standIn.Rig.Solve(pose) + bounce) * standIn.Scale;
        if (time < clip.LandTime)
        {
            float u = time / clip.LandTime;
            float air = _seatHeight + ((_landHeight - _seatHeight) * u * u) + (0.48f * u * (1f - u));
            height = Math.Max(height, air);
        }

        MoveAlong(agent, travel);

        // Someone who gets up from their back does so around the pelvis, not around the feet.
        float settle = _rises ? Smooth((time - clip.LandTime) / (clip.Duration - clip.LandTime - FadeOut)) : 0f;
        Vec2 right = new(_direction.y, -_direction.x);
        Vec2 feet = _path - (((right * _risePelvis.x) + (_direction * _risePelvis.y)) * settle);
        Vec3 home = new(feet.x, feet.y, _ground);
        agent.TeleportToPosition(home);
        agent.SetMovementDirection(_direction);
        agent.MovementInputVector = Vec2.Zero;

        if (_rises && !_rising && time >= clip.Duration - RiseLead)
        {
            _rising = true;
            GameTookOver = true;
            agent.SetActionChannel(0, RiseAction, true, 0, 0f, 1f, 0f);
        }

        float weight = MBMath.ClampFloat((clip.Duration - time) / FadeOut, 0f, 1f);
        standIn.Show(new Vec3(_path.x, _path.y, _ground + height), _direction, Smooth(weight), home, dt);

        if (!_landed && time >= clip.LandTime)
        {
            _landed = true;
            _onLand?.Invoke();
        }

        return true;
    }

    private static bool WasHit(Agent agent)
    {
        Agent.ActionCodeType type = agent.GetCurrentActionType(0);
        return type >= Agent.ActionCodeType.StrikeBegin && type < Agent.ActionCodeType.Count;
    }

    // Forward along the ride and a step to the left of the horse, stopping at walls, drops and the battle's edge.
    private void MoveAlong(Agent agent, float travel)
    {
        if (_blocked)
        {
            return;
        }

        Vec2 left = new(-_direction.y, _direction.x);
        Vec2 target = _start + (_direction * (_distance * travel)) + (left * (SideStep * Smooth(travel / 0.4f)));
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

    // Where the game's get-up animation has the body lying.
    private bool ReadRise(Agent agent)
    {
        MBActionSet actions = agent.ActionSet;
        if (!MBActionSet.CheckActionAnimationClipExists(actions, RiseAction))
        {
            DismountLog.Debug("the player's action set has no get-up animation");
            return false;
        }

        int rise = MBActionSet.GetAnimationIndexOfAction(actions, RiseAction);
        Vec3 pelvis = agent.GetBoneEntitialFrameAtAnimationProgress(0, rise, 0f).origin;
        Vec3 head = agent.GetBoneEntitialFrameAtAnimationProgress(
            agent.AgentVisuals.GetRealBoneIndex(HumanBone.Head), rise, 0f).origin;
        Vec2 lying = head.AsVec2 - pelvis.AsVec2;
        _risePelvis = pelvis.AsVec2;

        // The tumble ends with the head pointing backwards; turn it to where the get-up has the head.
        _riseYaw = lying.Length < 0.1f ? 0f : (float)(Math.Atan2(lying.x, -lying.y) * 180.0 / Math.PI);
        DismountLog.Debug($"  get-up: pelvis {pelvis.x:0.00} {pelvis.y:0.00} {pelvis.z:0.00}, yaw {_riseYaw:0}");
        return true;
    }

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
}
