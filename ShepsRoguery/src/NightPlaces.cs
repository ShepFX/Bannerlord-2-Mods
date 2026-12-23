using System;
using System.Collections.Generic;
using System.Linq;
using SandBox;
using SandBox.Missions.AgentBehaviors;
using SandBox.Missions.MissionLogics;
using SandBox.Objects;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Missions.Objectives;
using TaleWorlds.MountAndBlade.Objects;
using TaleWorlds.MountAndBlade.Source.Objects;

namespace ShepsRoguery
{
    /// <summary>Where a live job is played. Streets means the courtyard in a castle.</summary>
    public enum Spot { Vaults, Streets, Hall, Village }

    public static class NightPlaces
    {
        private static Spot? _last;

        public static bool Outdoors(Spot s) { return s == Spot.Streets || s == Spot.Village; }

        private static string LocationOf(Spot s) { return s == Spot.Vaults ? "prison" : s == Spot.Streets ? "center" : s == Spot.Hall ? "lordshall" : "village_center"; }

        /// <summary>The scene for this place, or null if there is none to use.</summary>
        public static string SceneOf(Settlement s, Spot spot, out Location where)
        {
            where = LocationComplex.Current?.GetLocationWithId(LocationOf(spot));
            if (where == null || s == null || (spot == Spot.Village) != s.IsVillage) return null;
            string scene = where.GetSceneName(s.IsVillage ? 1 : s.Town.GetWallLevel());
            return string.IsNullOrEmpty(scene) ? null : scene;
        }

        /// <summary>Which parts of the scene are used: the same ones as when the player walks in by day.</summary>
        public static string LevelsOf(Settlement s, Spot spot)
        {
            return spot == Spot.Vaults ? "prison_break" : spot == Spot.Village ? "land_raid" : Campaign.Current.Models.LocationModel.GetCivilianUpgradeLevelTag(s.Town.GetWallLevel());
        }

        /// <summary>Anywhere that exists here, but not the same place twice running.</summary>
        public static Spot Pick(Settlement s)
        {
            if (s.IsVillage) return Spot.Village;
            var open = new[] { Spot.Vaults, Spot.Streets, Spot.Hall }.Where(x => SceneOf(s, x, out _) != null).ToList();
            if (open.Count > 1 && _last != null) open.Remove(_last.Value);
            if (open.Count == 0) return Spot.Vaults;
            Spot spot = open[MBRandom.RandomInt(open.Count)];
            _last = spot;
            return spot;
        }

        public static string Where(NightJob j)
        {
            switch (j.Spot)
            {
                case Spot.Streets: return j.Place.IsCastle ? "in the castle courtyard" : "in the streets of " + j.Place.Name;
                case Spot.Hall: return "in the great hall";
                case Spot.Village: return "in " + j.Place.Name;
                default: return "in the vaults";
            }
        }

        /// <summary>
        /// Night, whatever the hour on the map. The numbers are the ones the game's own weather uses around midnight.
        /// </summary>
        public static void MakeNight(ref MissionInitializerRecord record, bool fog)
        {
            AtmosphereInfo a = record.AtmosphereOnCampaign;
            if (!CampaignTime.Now.IsNightTime)
            {
                a.SunInfo.Altitude = 120f;
                a.SunInfo.Color = new Vec3(0.05f, 0.05f, 0.1f);
                a.SunInfo.Brightness = 0.2f;
                a.SunInfo.Size = 0.12f;
                a.SunInfo.RayStrength = 0.5f;
                a.AmbientInfo.EnvironmentMultiplier = 0.001f;
                a.AmbientInfo.AmbientColor = new Vec3(0.15f, 0.3f, 0.5f);
                a.AmbientInfo.MieScatterStrength = 11f;
                a.AmbientInfo.RayleighConstant = 0.99f;
                a.SkyInfo.Brightness = 0.055f;
                a.FogInfo.Density = 0.05f;
                a.FogInfo.Color = new Vec3(0.99f, 0.75f, 0.65f);
                a.TimeInfo.TimeOfDay = 1f;
                a.TimeInfo.NightTimeFactor = 1f;
                a.PostProInfo.MinExposure = -2f;
                a.PostProInfo.MaxExposure = 2f;
                a.PostProInfo.BrightpassThreshold = 0.7f;
            }
            if (fog) a.FogInfo.Density += 0.6f;
            record.AtmosphereOnCampaign = a;
        }
    }

    /// <summary>A mark on the screen over a place the player has to find.</summary>
    public class Marker : MissionObjectiveTarget
    {
        private readonly string _name;
        private readonly Func<Vec3> _at;
        private readonly Func<bool> _shown;
        public Marker(string name, Func<Vec3> at, Func<bool> shown = null) { _name = name; _at = at; _shown = shown; }
        public override bool IsActive() { return _shown == null || _shown(); }
        public override TextObject GetName() { return new TextObject("{=!}" + _name); }
        public override Vec3 GetGlobalPosition() { return _at() + new Vec3(0f, 0f, 1.6f); }
    }

    /// <summary>
    /// Walking a round between a few points. The game's own patrols only work where a scene has patrol paths drawn into it,
    /// and only the vaults do.
    /// </summary>
    public class NightWatch : AgentBehavior
    {
        public List<Vec3> Route;
        public float MinWait = 3f, MaxWait = 12f;
        private int _at = -1;
        private bool _going;
        private float _until;

        public NightWatch(AgentBehaviorGroup group) : base(group) { }

        public override float GetAvailability(bool isSimulation)
        {
            return Route == null || Route.Count == 0 || OwnerAgent.IsAlarmed() || OwnerAgent.IsPatrollingCautious() ? 0f : 1f;
        }

        protected override void OnActivate()
        {
            OwnerAgent.SetMaximumSpeedLimit(1.05f, false);
            _going = false;
            _until = Mission.CurrentTime + MBRandom.RandomFloat * MaxWait * 0.5f;
        }

        protected override void OnDeactivate()
        {
            Navigator.ClearTarget();
            OwnerAgent.SetMaximumSpeedLimit(-1f, false);
        }

        public override void Tick(float dt, bool isSimulation)
        {
            if (Route == null || Route.Count == 0) return;
            float now = Mission.CurrentTime;
            if (!_going)
            {
                if (now < _until) return;
                _at = (_at + 1) % Route.Count;
                _going = true;
                _until = now + 60f;                              // stuck behind something: give up on this point
                if (OwnerAgent.Position.AsVec2.Distance(Route[_at].AsVec2) > 1.6f)
                    Navigator.SetTargetFrame(new WorldPosition(Mission.Scene, Route[_at]), 0f, 1.2f, -10f, Agent.AIScriptedFrameFlags.DoNotRun);
            }
            else if (OwnerAgent.Position.AsVec2.Distance(Route[_at].AsVec2) <= 1.6f || now > _until)
            {
                Navigator.ClearTarget();
                _going = false;
                _until = now + MinWait + MBRandom.RandomFloat * (MaxWait - MinWait);
            }
        }

        public override string GetDebugInfo() { return "Night watch"; }
    }

    /// <summary>The places in a scene where people can stand, and how far each one is on foot.</summary>
    public class Ground
    {
        public struct Post { public Vec3 At; public float Walk; }

        private readonly Mission _mission;
        private readonly int _closed = -1;                       // an area the game keeps people out of
        public readonly List<Post> Posts = new List<Post>();
        public readonly int Marked;                              // how many of them the scene itself provides

        public Ground(Mission mission, MissionAgentHandler handler, Vec3 from, bool patrolPathsOnly)
        {
            _mission = mission;
            NavigationMeshDeactivator off = mission.Scene.FindEntityWithTag("navigation_mesh_deactivator")?.GetFirstScriptOfType<NavigationMeshDeactivator>();
            if (off != null) _closed = off.DisableFaceWithId;
            var seen = new List<Vec3>();
            foreach (UsableMachine machine in Shuffled(handler.UsablePoints.Distinct().ToList()))
            {
                if (Posts.Count >= 110) break;
                string[] tags = machine.GameEntity.Tags;
                if (machine is SandBox.Objects.Usables.Passage || tags.Any(Unwanted)) continue;
                if (patrolPathsOnly && !tags.Concat(machine.GameEntity.GetChildren().SelectMany(c => c.Tags)).Any(t => t.StartsWith("stealth_agent"))
                    && !handler.GetAllUsablePointsWithTag("stealth_agent").Contains(machine)) continue;
                Vec3 at = machine.StandingPoints.Count > 0 ? machine.StandingPoints[0].GameEntity.GlobalPosition : machine.GameEntity.GlobalPosition;
                if (at.Distance(from) > 170f || seen.Any(p => p.DistanceSquared(at) < 4f) || !Open(at)) continue;
                seen.Add(at);
                float walk = Walk(from, at);
                if (walk >= 0f) Posts.Add(new Post { At = at, Walk = walk });
            }
            if (patrolPathsOnly) return;
            Marked = Posts.Count;
            // Some courtyards have only a handful of marked places. Any open ground will do for the rest.
            for (int tries = 0; Posts.Count < 24 && tries < 150; tries++)
            {
                Vec3 near = Posts.Count == 0 || tries % 6 == 0 ? from : Posts[MBRandom.RandomInt(Posts.Count)].At;
                Vec3 at = mission.GetRandomPositionAroundPoint(near, 3f, 16f);
                if (!Open(at) || at.Distance(from) > 170f || Posts.Any(p => p.At.Distance(at) < 3f)) continue;
                float walk = Walk(from, at);
                if (walk > 0f && walk < 200f) Posts.Add(new Post { At = at, Walk = walk });
            }
        }

        private static bool Unwanted(string tag)
        {
            return tag.Contains("prisoner") || tag.Contains("passage") || tag.Contains("cow") || tag.Contains("sheep") || tag.Contains("hog") || tag.Contains("goose") || tag.Contains("chicken")
                || tag.Contains("horse") || tag == "sp_cat" || tag == "sp_dog" || tag.Contains("throne") || tag.Contains("musician") || tag.Contains("hidden") || tag.Contains("mount");
        }

        public static List<T> Shuffled<T>(List<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int k = MBRandom.RandomInt(i + 1);
                T swap = list[i]; list[i] = list[k]; list[k] = swap;
            }
            return list;
        }

        /// <summary>Somewhere people are allowed to walk.</summary>
        public bool Open(Vec3 at)
        {
            return _mission.Scene.GetNavigationMeshForPosition(in at, out int group, 1.5f, false) != UIntPtr.Zero && (_closed < 0 || group != _closed);
        }

        /// <summary>How far it is on foot, or -1 if there is no way.</summary>
        public float Walk(Vec3 from, Vec3 to)
        {
            var a = new WorldPosition(_mission.Scene, from);
            var b = new WorldPosition(_mission.Scene, to);
            if (_mission.Scene.GetPathDistanceBetweenPositions(ref a, ref b, 0.4f, out float walk) && walk > 0f && !float.IsInfinity(walk) && !float.IsNaN(walk)) return walk;
            return _mission.Scene.DoesPathExistBetweenPositions(a, b) ? from.Distance(to) * 1.3f : -1f;
        }

        /// <summary>Points near one another that make a round.</summary>
        public List<Vec3> Round(Vec3 start, float reach, int stops)
        {
            var round = new List<Vec3> { start };
            foreach (Post p in Shuffled(Posts.ToList()))
            {
                if (round.Count >= stops) break;
                float d = p.At.Distance(start);
                if (d > 2.5f && d < reach && round.All(r => r.Distance(p.At) > 2.5f)) round.Add(p.At);
            }
            return round;
        }
    }
}
