using System;
using System.Collections.Generic;
using System.Linq;
using SandBox;
using SandBox.CampaignBehaviors;
using SandBox.Conversation.MissionLogics;
using SandBox.Missions;
using SandBox.Missions.AgentBehaviors;
using SandBox.Missions.MissionLogics;
using SandBox.Missions.MissionLogics.Towns;
using SandBox.Objects.Usables;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.AgentOrigins;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.MountAndBlade;
using TaleWorlds.MountAndBlade.Source.Missions.Handlers;
using TaleWorlds.MountAndBlade.Source.Missions;
using TaleWorlds.MountAndBlade.Missions.MissionLogics;
using TaleWorlds.MountAndBlade.Missions.Objectives;

namespace ShepsRoguery
{
    /// <summary>
    /// Someone who takes part in a live job without the campaign noticing. The game's own origin would record a lord who
    /// falls here as killed in battle on the spot; what really happens to them is decided after the mission.
    /// </summary>
    public class QuietOrigin : SimpleAgentOrigin, IAgentOriginBase
    {
        public QuietOrigin(CharacterObject who) : base(who) { }
        void IAgentOriginBase.SetKilled() { }
        void IAgentOriginBase.SetWounded() { }
        IBattleCombatant IAgentOriginBase.BattleCombatant { get { return null; } }
    }

    /// <summary>What the player has to do, shown in the corner of the screen during a live job.</summary>
    public class NightObjective : MissionObjective
    {
        private readonly string _id, _name, _about;
        private readonly Func<int> _progress;                    // 0 to 100, or null for a job without a bar

        public NightObjective(Mission mission, string id, string name, string about, Func<int> progress = null) : base(mission)
        {
            _id = id; _name = name; _about = about; _progress = progress;
        }

        public override string UniqueId { get { return _id; } }
        public override TextObject Name { get { return new TextObject("{=!}" + _name); } }
        public override TextObject Description { get { return new TextObject("{=!}" + _about); } }

        public override MissionObjectiveProgressInfo GetCurrentProgress()
        {
            return _progress == null ? default(MissionObjectiveProgressInfo)
                : new MissionObjectiveProgressInfo { RequiredProgressAmount = 100, CurrentProgressAmount = _progress() };
        }
    }

    public static class NightMission
    {
        /// <summary>
        /// The game's prison break mission with its own objectives, in any of several places. It keeps the name, so the game
        /// adds the same screens: the alarm bars over guards' heads, the countdown when one raises the alarm, and the objective list.
        /// </summary>
        public static void Open(NightJob job, string scene, Location where)
        {
            bool outdoors = NightPlaces.Outdoors(job.Spot), fog = outdoors && Ledger.Roll(25);
            MissionInitializerRecord record = SandBoxMissions.CreateSandBoxMissionInitializerRecord(scene, NightPlaces.LevelsOf(job.Place, job.Spot), !outdoors, DecalAtlasGroup.Town);
            record.DisableCorpseFadeOut = true;
            if (job.Spot != Spot.Vaults) NightPlaces.MakeNight(ref record, fog);
            Mission mission = MissionState.OpenNew("PrisonBreak", record, _ =>
            {
                var parts = new List<MissionBehavior>
                {
                    new MissionOptionsComponent(),
                    new CampaignMissionComponent(),
                    new MissionBasicTeamLogic(),
                    new BasicLeaveMissionLogic(),
                    new LeaveMissionLogic(NightWorkBehavior.AfterMenu),
                    new SandBoxMissionHandler(),
                    new BattleAgentLogic(),
                    new MissionAgentLookHandler(),
                    new MissionAgentHandler(),
                    new StealthAreaMissionLogic(),
                    new MissionLocationLogic(where, job.Spot == Spot.Vaults ? "sp_prison_break" : "spawnpoint_player"),
                    new HeroSkillHandler(),
                    new AgentHumanAILogic(),
                    new MissionFacialAnimationHandler(),
                    new LocationItemSpawnHandler(),
                    new MissionObjectiveLogic(),
                    new NightMissionController(job, where, fog),
                    new CorpseDraggingMissionLogic(),
                    new StealthFailCounterMissionLogic(),
                    new VisualTrackerMissionBehavior(),
                    new EquipmentControllerLeaveLogic(),
                    new BattleSurgeonLogic()
                };
                if (job.Spot == Spot.Vaults) parts.Add(new StealthPatrolPointMissionLogic());
                if (outdoors)
                {
                    parts.Add(new MissionSettlementPrepareLogic());
                    parts.Add(new MissionHardBorderPlacer());
                    parts.Add(new MissionBoundaryPlacer());
                }
                return parts.ToArray();
            });
            mission.ForceNoFriendlyFire = true;
        }
    }

    /// <summary>Runs one live job: puts guards and target in place, watches what the player does, and reports how it went.</summary>
    public class NightMissionController : MissionLogic
    {
        private const string TargetTag = "sp_prison_break_prisoner", PostTag = "sp_guard";
        private const float ListenRange = 7f, TooClose = 2.2f, ShakenOff = 12f, Near = 40f;

        private readonly NightJob _job;
        private readonly Location _place;
        private readonly bool _fog;
        private readonly List<LocationCharacter> _placed = new List<LocationCharacter>();
        private readonly HashSet<Agent> _guards = new HashSet<Agent>();
        private readonly HashSet<Agent> _sawPlayer = new HashSet<Agent>();
        private readonly Dictionary<Agent, Stranger> _strangers = new Dictionary<Agent, Stranger>();
        private Agent _target, _other, _decoy;
        private Location _home;                                  // where a lord was before he was moved here
        private LocationCharacter _atHome;
        private Surprise _surprise;
        private Ground _ground;
        private MissionObjectiveLogic _objectives;
        private StealthFailCounterMissionLogic _counter;
        private bool _ready, _done, _spoiled, _alarmFailed, _broken, _ended;
        private float _heard, _needed, _warned, _sinceDoors;
        private bool _atDoor, _keys;
        private int _told;
        private string[] _talk;
        private Vec3 _stop;                                      // the second stop, once the keys are in hand
        private float _worked, _inspection = -1f, _left = -1f, _noise = -1f;

        public NightMissionController(NightJob job, Location place, bool fog) { _job = job; _place = place; _fog = fog; }

        private bool Vaults { get { return _job.Spot == Spot.Vaults; } }
        private bool Outdoors { get { return NightPlaces.Outdoors(_job.Spot); } }
        private bool Interacts { get { return _job.Kind == JobKind.Strongroom || _job.Kind == JobKind.Plant || _job.Kind == JobKind.Sabotage; } }
        private bool Hunted
        {
            get
            {
                Vec3 me = Agent.Main.Position;
                return _guards.Any(g => g.IsActive() && !g.IsAlarmStateNormal() && (g.IsAlarmed() || !Outdoors || g.Position.Distance(me) < Near))
                    || _job.Kind == JobKind.Assassinate && _target != null && _target.IsActive() && !_target.IsAlarmStateNormal();
            }
        }
        private bool Alarmed { get { return _guards.Any(g => g.IsActive() && g.IsAlarmed()); } }

        public override void OnCreated()
        {
            base.OnCreated();
            Mission.DoesMissionRequireCivilianEquipment = false;
        }

        public override void OnBehaviorInitialize()
        {
            Game.Current.EventManager.RegisterEvent<OnStealthMissionCounterFailedEvent>(OnAlarmRanOut);
        }

        public override void AfterStart()
        {
            try { SetUp(); }
            catch (Exception e)
            {
                Ui.Error("setting up a night job", e);
                _broken = true;
            }
        }

        private List<UsableMachine> Doors { get { return Mission.GetMissionBehavior<MissionAgentHandler>().TownPassageProps ?? new List<UsableMachine>(); } }

        private void SetUp()
        {
            Mission.SetMissionMode(MissionMode.Stealth, true);
            Mission.IsInventoryAccessible = false;
            Mission.IsQuestScreenAccessible = false;
            Mission.IsKingdomWindowAccessible = false;
            _counter = Mission.GetMissionBehavior<StealthFailCounterMissionLogic>();
            if (_counter != null)
            {
                _counter.FailCounterSeconds = Math.Max(3f, Settings.AlarmSeconds + (_fog ? 5f : 0f));
                _counter.SetFailTexts(new TextObject("{=!}The alarm is raised"), new TextObject("{=!}Bells, boots, torches. Every way out fills up with guards."));
            }
            var handler = Mission.GetMissionBehavior<MissionAgentHandler>();
            List<UsableMachine> doors = Doors;
            foreach (UsableMachine door in doors) door.Deactivate();
            if (!Vaults && Mission.Scene.FindEntityWithTag("spawnpoint_player") == null) { _broken = true; return; }

            Mission.AllowAiTicking = false;
            PlayerEncounter.LocationEncounter?.RemoveAllAccompanyingCharacters();   // this is work for one: a companion at your heels gets you both seen
            SandBoxHelpers.MissionHelper.SpawnPlayer(false, true);
            if (Agent.Main == null) { _broken = true; return; }
            _job.Pockets.Clear();
            _surprise = NightSurprises.Pick(_job);
            if (Vaults) FillVaults(handler);
            else FillPlace(handler, doors);
            Mission.AllowAiTicking = true;
            if (_target == null) { _broken = true; return; }

            Agent.Main.SetClothingColor1(4279111698u);
            Agent.Main.SetClothingColor2(4279111698u);
            Agent.Main.UpdateSpawnEquipmentAndRefreshVisuals(Hero.MainHero.StealthEquipment);
            Agent.Main.Formation = new Formation(Mission.Teams.Player, 0);
            Mission.FocusableObjectInformationProvider.AddInfoCallback(Describe);
            _needed = Math.Max(10f, 28f - Ledger.Roguery / 15f);
            _talk = NightSurprises.Whispers();
            float walk = Math.Max(20f, _ground.Walk(Agent.Main.Position, _target.Position));
            if (_surprise == Surprise.Hurry) _left = 75f + walk * 2.5f + (_job.Kind == JobKind.Eavesdrop ? _needed : 0f);
            if (_surprise == Surprise.Noises) _noise = 25f;
            if (_surprise == Surprise.Inspection) _inspection = 60f + MBRandom.RandomFloat * 60f;

            string line = NightSurprises.Line(_surprise, _job);
            _objectives = Mission.GetMissionBehavior<MissionObjectiveLogic>();
            var goal = new NightObjective(Mission, "sr_night_goal", _job.GoalName, _job.GoalText + (line == "" ? "" : " " + line),
                _job.Kind == JobKind.Eavesdrop ? () => (int)Math.Min(100f, _heard / _needed * 100f) : (Func<int>)null);
            if (Outdoors)
            {
                // A town is too big to search in the dark, so the player knows roughly where to go.
                Vec3 at = _target.Position;
                goal.AddTarget(new Marker(_job.TargetName, () => at, () => !_done && !_spoiled));
                if (_decoy != null)
                {
                    Vec3 second = _decoy.Position;
                    goal.AddTarget(new Marker(_job.TargetName, () => second, () => !_done && !_spoiled));
                }
            }
            _objectives?.StartObjective(goal);
            Tell(_job.GoalText);
            if (line != "") Tell(line);
            if (_fog) Tell("There is a thick fog. They will take longer to sort themselves out if they see you.");
            foreach (Stranger s in _strangers.Values) Tell(s.Hint);
            Tell(Outdoors ? "Hold Tab to leave if you change your mind." : "Go back out of the door if you change your mind.");
            _ready = true;
            UpdateDoors();
        }

        public override void OnAfterMissionLoadingFinished() { Mission.OnInitialSpawnCompleted(); }

        // ---- Who is where

        private int GuardsTonight
        {
            get
            {
                int n = _job.Spot == Spot.Hall ? (_job.Guards + 1) / 3 : _job.Spot == Spot.Village ? _job.Guards / 2 + 1 : _job.Guards;
                int step = _job.Spot == Spot.Hall ? 1 : 2;
                if (_surprise == Surprise.ShortShift) n -= step;
                if (_surprise == Surprise.DoubleWatch) n += step;
                return Math.Max(1, n);
            }
        }

        /// <summary>
        /// Only the people for this job. The usual way of filling a location also asks every other part of the game who should
        /// be here, and would bring in the regular dungeon guards and prisoners.
        /// </summary>
        private void FillVaults(MissionAgentHandler handler)
        {
            var guards = Campaign.Current.GetCampaignBehavior<PrisonBreakCampaignBehavior>();
            for (int i = 0; guards != null && i < GuardsTonight; i++)
            {
                LocationCharacter guard = guards.CreatePrisonBreakGuard();
                guard.ForceSpawnInSpecialTargetTag = true;       // no free post left: leave this one out
                Agent agent = Place(handler, guard);
                if (agent != null) _guards.Add(agent);
            }
            FindLordAtHome();
            _target = Place(handler, Mark());
            if (_target == null) return;

            // The usual spot half of the time. Otherwise somewhere the patrols can walk to, so the player can too.
            _ground = new Ground(Mission, handler, Agent.Main.Position, true);
            float usual = _ground.Walk(Agent.Main.Position, _target.Position);
            if (usual > 0f && MBRandom.RandomFloat < 0.6f)
            {
                List<Ground.Post> spots = _ground.Posts.Where(p => p.Walk > usual * 0.5f && p.At.Distance(Agent.Main.Position) > 14f && _guards.All(g => g.Position.Distance(p.At) > 4f)).ToList();
                if (spots.Count > 0) _target.TeleportToPosition(spots[MBRandom.RandomInt(spots.Count)].At);
            }
            FillRest(handler);
            foreach (Agent agent in _guards.ToList()) if (IsPatrol(agent)) handler.SimulateAgent(agent);
        }

        private static bool IsPatrol(Agent a) { return a.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>()?.HasBehavior<PatrolAgentBehavior>() == true; }

        /// <summary>Streets, courtyards, halls and villages: these scenes know nothing of guards and thieves, so everybody is placed by hand.</summary>
        private void FillPlace(MissionAgentHandler handler, List<UsableMachine> doors)
        {
            if (_job.Spot == Spot.Streets && doors.Count > 0 && MBRandom.RandomFloat < 0.65f) StartAtDoor(doors[MBRandom.RandomInt(doors.Count)]);
            Vec3 start = Agent.Main.Position;
            _ground = new Ground(Mission, handler, start, false);
            if (_ground.Marked < 8 && Outdoors && doors.Count > 0)
            {
                // The gate of some castles is a long ride from the courtyard. Start inside instead.
                StartAtDoor(doors[MBRandom.RandomInt(doors.Count)]);
                start = Agent.Main.Position;
                _ground = new Ground(Mission, handler, start, false);
            }
            List<Ground.Post> far = _ground.Posts.Where(p => p.Walk >= 50f && p.Walk <= 140f && p.At.Distance(start) > 30f).ToList();
            if (!Outdoors || far.Count == 0)
            {
                List<Ground.Post> sorted = _ground.Posts.Where(p => p.Walk < 200f).OrderByDescending(p => p.Walk).ToList();
                far = sorted.Take(Math.Max(1, sorted.Count / 3)).Where(p => p.At.Distance(start) > 9f).ToList();
            }
            if (far.Count == 0) return;                          // nowhere to put anybody: the job moves to the vaults
            Vec3 at = far[MBRandom.RandomInt(far.Count)].At;

            FindLordAtHome();
            _target = PlaceAt(handler, Mark(), at, Facing(), false);
            if (_target == null) return;

            float wide = Outdoors ? 9f : 3.5f, clear = Outdoors ? 20f : 8f, quiet = _job.Kind == JobKind.Eavesdrop ? (Outdoors ? 10f : 5f) : Outdoors ? 5f : 3f;
            float line = start.Distance(at);
            List<Vec3> posts = _ground.Posts.Select(p => p.At).Where(p => p.Distance(start) >= clear && p.Distance(at) >= quiet)
                .OrderBy(p => p.Distance(start) + p.Distance(at) - line + MBRandom.RandomFloat * line * 0.5f).ToList();
            var taken = new List<Vec3>();
            foreach (Vec3 post in posts)
            {
                if (taken.Count >= GuardsTonight) break;
                if (taken.Any(t => t.Distance(post) < wide)) continue;
                taken.Add(post);
                bool still = MBRandom.RandomFloat < 0.25f;
                Watchman(handler, post, still ? null : _ground.Round(post, Outdoors ? 30f : 10f, 2 + MBRandom.RandomInt(2)), (post - start).AsVec2);   // looking the other way as the player comes in
            }
            if (Outdoors)
            {
                CultureObject c = _job.Place.Culture;
                CharacterObject[] folk = _job.Spot == Spot.Village ? new[] { c.Villager, c.VillageWoman } : new[] { c.Townsman, c.Townswoman, c.Beggar };
                for (int i = 0; i < 4; i++) Bystander(handler, folk[MBRandom.RandomInt(folk.Length)] ?? c.Townsman, start, at, true);
            }
            FillRest(handler);
        }

        /// <summary>What is the same everywhere: the second man, tonight's surprise, and anybody else who happens to be about.</summary>
        private void FillRest(MissionAgentHandler handler)
        {
            if (_job.Kind == JobKind.Assassinate)
            {
                _target.Health = _target.HealthLimit;
                _target.SetAgentFlags(_target.GetAgentFlags() | AgentFlag.CanGetAlarmed);
            }
            else MakeHarmless(_target);
            Vec3 start = Agent.Main.Position, at = _target.Position;
            CultureObject culture = _job.Place.Culture;

            if (_job.Kind == JobKind.Eavesdrop)
            {
                Vec3 beside = Mission.GetRandomPositionAroundPoint(at, 0.9f, 1.5f);
                _other = PlaceAt(handler, Person(culture.Townsman, false), beside, (at - beside).AsVec2, false);
                if (_other != null) MakeHarmless(_other);
            }
            if (_surprise == Surprise.Restless) Walk(_target, _ground.Round(at, Outdoors ? 25f : 12f, 3), 6f, 16f);
            if (_surprise == Surprise.Lookalike)
            {
                List<Vec3> spots = _ground.Posts.Select(p => p.At).Where(p => p.Distance(start) > (Outdoors ? 25f : 8f) && p.Distance(at) > (Outdoors ? 20f : 7f) && p.Distance(at) < 80f).ToList();
                if (spots.Count > 0) _decoy = PlaceAt(handler, Mark(), spots[MBRandom.RandomInt(spots.Count)], Facing(), false);
                if (_decoy != null) MakeHarmless(_decoy);
                else _surprise = Surprise.None;
            }
            if (_surprise == Surprise.Bodyguard)
            {
                Vec3 beside = Mission.GetRandomPositionAroundPoint(at, 2.5f, 4f);
                Watchman(handler, beside, null, (beside - at).AsVec2);
            }
            List<Stranger> about = Ground.Shuffled(Stranger.All());
            int count = MBRandom.RandomFloat < 0.7f ? 1 : 0;
            for (int i = 0; i < count; i++)
            {
                CharacterObject who = about[i].Code.StartsWith("gold") ? culture.ArtisanNotary : about[i].Code == "papers" ? culture.MerchantNotary : about[i].Code == "friend" ? culture.Beggar : culture.Townsman;
                Agent agent = Bystander(handler, who ?? culture.Townsman, start, at, about[i].Code.StartsWith("loot"));
                if (agent != null) _strangers[agent] = about[i];
            }
        }

        private void FindLordAtHome()
        {
            if (_job.Kind != JobKind.Assassinate) return;
            _home = LocationComplex.Current?.GetLocationOfCharacter(_job.Target);
            _atHome = _home?.GetLocationCharacter(_job.Target);
        }

        private void StartAtDoor(UsableMachine door)
        {
            if (door.StandingPoints.Count == 0) return;
            MatrixFrame frame = door.StandingPoints[0].GameEntity.GetGlobalFrame();
            Vec3 at = frame.origin;
            if (Mission.Scene.GetNavigationMeshForPosition(in at) == UIntPtr.Zero) return;
            Agent.Main.TeleportToPosition(at);
            Vec3 away = -frame.rotation.f;
            away.z = 0f;
            if (away.LengthSquared > 0.01f) Agent.Main.LookDirection = away.NormalizedCopy();
        }

        private static Vec2 Facing()
        {
            float turn = MBRandom.RandomFloat * 6.283f;
            return new Vec2((float)Math.Cos(turn), (float)Math.Sin(turn));
        }

        private Agent Place(MissionAgentHandler handler, LocationCharacter who)
        {
            _place.AddCharacter(who);
            _placed.Add(who);
            Agent agent = handler.SpawnDefaultLocationCharacter(who);
            if (agent != null || who.SpecialTargetTag != TargetTag) return agent;
            who.ForceSpawnInSpecialTargetTag = false;            // no such spot in this scene: any other will do
            return handler.SpawnDefaultLocationCharacter(who);
        }

        private Agent PlaceAt(MissionAgentHandler handler, LocationCharacter who, Vec3 at, Vec2 facing, bool torch)
        {
            _place.AddCharacter(who);
            _placed.Add(who);
            MatrixFrame frame = MatrixFrame.Identity;
            frame.origin = at;
            if (facing.LengthSquared > 0.01f)
            {
                frame.rotation.f = facing.Normalized().ToVec3();
                frame.rotation.OrthonormalizeAccordingToForwardAndKeepUpAsZAxis();
            }
            Agent agent = handler.SpawnWanderingAgentWithInitialFrame(who, frame, WeakGameEntity.Invalid);
            if (agent == null) return null;
            if (who.IsVisualTracked) Mission.GetMissionBehavior<VisualTrackerMissionBehavior>()?.RegisterLocalOnlyObject(agent);
            if (torch) agent.TryToWieldWeaponInSlot(EquipmentIndex.ExtraWeaponSlot, Agent.WeaponWieldActionType.InstantAfterPickUp, true);
            return agent;
        }

        private LocationCharacter Mark()
        {
            CultureObject c = _job.Place.Culture;
            if (_job.Kind == JobKind.Assassinate) return Person(_job.Target.CharacterObject, true);
            return Person(_job.Kind == JobKind.Strongroom ? c.MerchantNotary ?? c.Townsman : _job.Kind == JobKind.Eavesdrop ? c.MerchantNotary ?? c.Townsman : c.Townsman, false, _job.Cased);
        }

        private LocationCharacter Person(CharacterObject who, bool enemy, bool tracked = false)
        {
            AgentData data = new AgentData(new QuietOrigin(who)).Age((int)Math.Max(20f, who.Age)).NoHorses(true);
            return new LocationCharacter(data, enemy ? (LocationCharacter.AddBehaviorsDelegate)Wary : SandBoxManager.Instance.AgentBehaviorManager.AddCompanionBehaviors,
                TargetTag, true, enemy ? LocationCharacter.CharacterRelations.Enemy : LocationCharacter.CharacterRelations.Friendly,
                ActionSetCode.GenerateActionSetNameWithSuffix(data.AgentMonster, data.AgentIsFemale, enemy ? "_guard" : "_villager"), true,
                isVisualTracked: tracked || enemy && _job.Cased, forceSpawnOnSpecialTargetTag: true);
        }

        /// <summary>The same men as in the vaults, but on a round of their own, and with torches after dark.</summary>
        private void Watchman(MissionAgentHandler handler, Vec3 at, List<Vec3> round, Vec2? facing = null)
        {
            LocationCharacter like = Campaign.Current.GetCampaignBehavior<PrisonBreakCampaignBehavior>()?.CreatePrisonBreakGuard();
            if (like == null) return;
            AgentData data = like.AgentData;
            ItemObject torch = Outdoors && MBRandom.RandomFloat < 0.6f ? TaleWorlds.ObjectSystem.MBObjectManager.Instance.GetObject<ItemObject>("torch") : null;
            if (torch != null && data.AgentOverridenEquipment != null)
            {
                Equipment gear = data.AgentOverridenEquipment.Clone();
                gear[EquipmentIndex.ExtraWeaponSlot] = new EquipmentElement(torch);
                data.Equipment(gear);
            }
            var who = new LocationCharacter(data, Wary, PostTag, true, LocationCharacter.CharacterRelations.Enemy, like.ActionSetCode, false);
            Agent agent = PlaceAt(handler, who, at, facing ?? Facing(), torch != null && data.AgentOverridenEquipment != null);
            if (agent == null) return;
            agent.SetAgentFlags(agent.GetAgentFlags() | AgentFlag.CanGetAlarmed);
            _guards.Add(agent);
            if (round != null && round.Count > 1) Walk(agent, round, 3f, 12f);
        }

        /// <summary>Somebody with no part in this, who will not raise the alarm.</summary>
        private Agent Bystander(MissionAgentHandler handler, CharacterObject who, Vec3 start, Vec3 target, bool walks)
        {
            List<Vec3> spots = _ground.Posts.Select(p => p.At).Where(p => p.Distance(start) > 8f && p.Distance(target) > (Outdoors ? 9f : 4f)
                && Mission.Agents.All(a => a.Position.Distance(p) > 2f) && p.Distance(start) < start.Distance(target) + 30f).ToList();
            if (who == null || spots.Count == 0) return null;
            Vec3 at = spots[MBRandom.RandomInt(spots.Count)];
            Agent agent = PlaceAt(handler, Person(who, false), at, Facing(), false);
            if (agent == null) return null;
            MakeHarmless(agent);
            if (walks) Walk(agent, _ground.Round(at, Outdoors ? 40f : 12f, 3), 4f, 20f);
            return agent;
        }

        private static void Walk(Agent agent, List<Vec3> round, float minWait, float maxWait)
        {
            DailyBehaviorGroup daily = agent.GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<DailyBehaviorGroup>();
            if (daily == null || round.Count < 2) return;
            NightWatch watch = daily.AddBehavior<NightWatch>();
            watch.Route = round;
            watch.MinWait = minWait;
            watch.MaxWait = maxWait;
        }

        /// <summary>Stands where he is, but he has eyes and ears, and he can fight.</summary>
        private static void Wary(IAgent agent)
        {
            SandBoxManager.Instance.AgentBehaviorManager.AddFixedGuardBehaviors(agent);
            ((Agent)agent).GetComponent<CampaignAgentComponent>()?.AgentNavigator?.GetBehaviorGroup<AlarmedBehaviorGroup>()?.AddBehavior<CautiousBehavior>();
        }

        /// <summary>The same treatment the game gives a prisoner waiting to be freed: no side, no fear and no wandering off.</summary>
        private static void MakeHarmless(Agent agent)
        {
            AgentNavigator navigator = agent.GetComponent<CampaignAgentComponent>()?.AgentNavigator;
            navigator?.GetBehaviorGroup<DailyBehaviorGroup>()?.RemoveBehavior<WalkingBehavior>();
            navigator?.RemoveBehaviorGroup<AlarmedBehaviorGroup>();
            agent.SetAgentFlags(agent.GetAgentFlags() & ~AgentFlag.CanGetAlarmed);
            agent.SetTeam(null, false);
        }

        // ---- While it runs

        public override void OnMissionTick(float dt)
        {
            if (_ended) return;
            if (_broken)
            {
                _ended = true;
                Mission.EndMission();
                return;
            }
            if (!_ready || Agent.Main == null || !Agent.Main.IsActive()) return;
            if ((_done || _spoiled) && _counter != null)
            {
                // The deed is done: from here on being seen means a fight for the door, not the end of the job.
                Mission.RemoveMissionBehavior(_counter);
                _counter = null;
            }
            if (_atDoor)
            {
                _ended = true;
                if (!Mission.MissionEnded) Mission.EndMission();
                return;
            }
            _sinceDoors += dt;
            if (_sinceDoors > 0.5f) { _sinceDoors = 0f; UpdateDoors(); }
            if (_done || _spoiled) return;
            if (_job.Kind == JobKind.Eavesdrop) Listen(dt);
            if (_keys) Work(dt);
            Events(dt);
        }

        /// <summary>The second stop: stay by the chest or the side door until the work is finished.</summary>
        private void Work(float dt)
        {
            if (Agent.Main.Position.Distance(_stop) > 2.5f || Hunted) return;
            _worked += dt;
            if (_worked >= 6f) Done(_job.DoneText);
        }

        /// <summary>Things that happen while the player is busy.</summary>
        private void Events(float dt)
        {
            if (_inspection > 0f && (_inspection -= dt) <= 0f)
            {
                Vec3 me = Agent.Main.Position;
                List<Vec3> posts = _ground.Posts.Select(p => p.At).Where(p => p.Distance(me) > (Outdoors ? 35f : 14f)).OrderByDescending(p => p.Distance(me)).Take(4).ToList();
                if (posts.Count > 0 && _target.IsActive())
                {
                    var handler = Mission.GetMissionBehavior<MissionAgentHandler>();
                    for (int i = 0; i < 2; i++)
                    {
                        Vec3 from = posts[Math.Min(i, posts.Count - 1)];
                        List<Vec3> round = _ground.Round(_target.Position, Outdoors ? 30f : 12f, 3);
                        round.Add(from);
                        if (posts.Count > i) Watchman(handler, from, round);
                    }
                    Tell("The guard is changing. More men are coming on duty.");
                }
            }
            if (_left > 0f)
            {
                float before = _left;
                _left -= dt;
                if (before > 45f && _left <= 45f) Tell("Your mark is getting ready to leave. Less than a minute!");
                else if (_left <= 0f && !_keys && !Alarmed)
                {
                    if (_target.IsActive()) _target.FadeOut(false, true);
                    if (_other != null && _other.IsActive()) _other.FadeOut(false, true);
                    Spoiled("Too late. Your mark has gone.");
                }
            }
            if (_noise > 0f && (_noise -= dt) <= 0f)
            {
                _noise = 45f + MBRandom.RandomFloat * 30f;
                Vec3 me = Agent.Main.Position;
                Agent guard = _guards.Where(g => g.IsActive() && g.IsAlarmStateNormal() && g.Position.Distance(me) > 8f).OrderBy(g => g.Position.Distance(me)).FirstOrDefault();
                if (guard == null) return;
                // Away from the player, so that it draws them off and never towards him.
                Vec3 off = guard.Position - me;
                off.z = 0f;
                Vec3 crash = guard.Position + off.NormalizedCopy() * 9f;
                if (!_ground.Open(crash)) return;
                Mission.AddSoundAlarmFactorToAgents(Agent.Main, in crash, 13f);
                Tell("A crash in the dark. The guards go to look.");
            }
        }

        private void Listen(float dt)
        {
            if (_target == null || !_target.IsActive()) return;
            float distance = Agent.Main.Position.Distance(_target.Position);
            if (_other != null && _other.IsActive()) distance = Math.Min(distance, Agent.Main.Position.Distance(_other.Position));
            _warned -= dt;
            if (distance > ListenRange || Alarmed) return;
            if (distance < TooClose)
            {
                if (_warned <= 0f) { Tell("Not so close! They have stopped talking."); _warned = 6f; }
                return;
            }
            _heard += dt;
            if (_told < _talk.Length && _heard > _needed * (_told + 1) / (_talk.Length + 1)) Tell("\"" + _talk[_told++] + "\"");
            if (_heard >= _needed) Done("You have heard enough. " + _job.WayOut);
        }

        private void Done(string word)
        {
            if (_done || _spoiled) return;
            _done = true;
            _objectives?.CompleteCurrentObjective();
            _objectives?.StartObjective(new NightObjective(Mission, "sr_night_escape", "Get out", _job.WayOut + " You cannot leave with guards at your heels."));
            Tell(word);
            UpdateDoors();
        }

        private void Spoiled(string word)
        {
            if (_done || _spoiled) return;
            _spoiled = true;
            _objectives?.CompleteCurrentObjective();
            _objectives?.StartObjective(new NightObjective(Mission, "sr_night_escape", "Get out", "There is nothing more to do here. " + _job.WayOut));
            Tell(word);
            UpdateDoors();
        }

        private static void Tell(string text) { MBInformationManager.AddQuickInformation(new TextObject("{=!}" + text)); }

        /// <summary>
        /// Before the deed, nobody may be looking. Afterwards it is enough to have shaken them off: a guard who has raised the
        /// alarm never calms down again, and one stuck behind a door must not keep the player here for ever.
        /// </summary>
        private bool Cornered
        {
            get
            {
                if (!_done && !_spoiled) return Hunted;
                return _guards.Any(g => g.IsActive() && g.IsAlarmed() && g.Position.Distance(Agent.Main.Position) < ShakenOff);
            }
        }

        private void UpdateDoors()
        {
            if (!_ready || Agent.Main == null || !Agent.Main.IsActive()) return;
            bool open = !Cornered;
            foreach (UsableMachine door in Doors)
            {
                if (open) door.Activate(); else door.Deactivate();
            }
        }

        /// <summary>The way out works even where the game would not let the player into the room behind the door.</summary>
        public override void OnObjectUsed(Agent userAgent, UsableMissionObject usedObject)
        {
            if (_ready && userAgent == Agent.Main && usedObject is SandBox.Objects.PassageUsePoint && !Cornered) _atDoor = true;
        }

        private bool IsMark(Agent a) { return Interacts && !_done && !_spoiled && !_keys && a != null && (a == _target || a == _decoy); }

        public override bool IsThereAgentAction(Agent userAgent, Agent otherAgent)
        {
            return _ready && userAgent == Agent.Main && otherAgent != null && otherAgent.IsActive() && (IsMark(otherAgent) || _strangers.ContainsKey(otherAgent));
        }

        public override void OnAgentInteraction(Agent userAgent, Agent agent, sbyte agentBoneIndex)
        {
            if (!IsThereAgentAction(userAgent, agent)) return;
            if (Alarmed) { Tell("Not with guards running at you!"); return; }
            if (_strangers.TryGetValue(agent, out Stranger stranger))
            {
                _strangers.Remove(agent);
                _job.Pockets.Add(stranger.Code);
                Tell(stranger.Result);
            }
            else if (agent == _decoy)
            {
                _decoy = null;
                Tell("This is the wrong man. He has nothing you need, and he does not notice. Find the other one.");
            }
            else HaveKeys();
        }

        /// <summary>That is the end of it, or half of it if there is a second stop tonight.</summary>
        private void HaveKeys()
        {
            if (_surprise == Surprise.TwoStops)
            {
                Vec3 me = Agent.Main.Position;
                float least = Outdoors ? 20f : 7f;
                List<Vec3> spots = _ground.Posts.Select(p => p.At).Where(p => p.Distance(me) > least && p.Distance(me) < 60f).ToList();
                if (spots.Count > 0)
                {
                    _keys = true;
                    _stop = spots[MBRandom.RandomInt(spots.Count)];
                    var goal = new NightObjective(Mission, "sr_night_stop", "Reach the " + _job.SecondStop.ToLower(), _job.SecondText, () => (int)Math.Min(100f, _worked / 6f * 100f));
                    goal.AddTarget(new Marker(_job.SecondStop, () => _stop, () => !_done && !_spoiled));
                    _objectives?.StartObjective(goal);
                    Tell(_job.SecondText);
                    return;
                }
            }
            Done(_job.DoneText);
        }

        private void Describe(Agent requester, IFocusable thing, bool isInteractable, out FocusableObjectInformation info)
        {
            info = default(FocusableObjectInformation);
            if (!requester.IsMainAgent || !(thing is Agent agent) || !IsThereAgentAction(requester, agent)) return;
            _strangers.TryGetValue(agent, out Stranger stranger);
            MBTextManager.SetTextVariable("USE_KEY", HyperlinkTexts.GetKeyHyperlinkText(HotKeyManager.GetHotKeyId("CombatHotKeyCategory", 13)));
            info.PrimaryInteractionText = new TextObject("{=!}" + (stranger?.Name ?? _job.TargetName));
            info.SecondaryInteractionText = GameTexts.FindText("str_key_action");
            info.SecondaryInteractionText.SetTextVariable("KEY", GameTexts.FindText("str_ui_agent_interaction_use"));
            info.SecondaryInteractionText.SetTextVariable("ACTION", new TextObject("{=!}" + (stranger?.Action ?? _job.ActionText)));
            info.IsActive = true;
        }

        public override void OnAgentAlarmedStateChanged(Agent agent, Agent.AIStateFlag flag)
        {
            if (_guards.Contains(agent) && agent.IsAlarmed()) _sawPlayer.Add(agent);
            UpdateDoors();
        }

        public override void OnAgentRemoved(Agent affectedAgent, Agent affectorAgent, AgentState agentState, KillingBlow blow)
        {
            _guards.Remove(affectedAgent);
            _sawPlayer.Remove(affectedAgent);                    // dead men tell no tales
            _strangers.Remove(affectedAgent);
            if (affectedAgent == _decoy) { _decoy = null; Tell("That was the wrong man."); }
            if (agentState != AgentState.Killed && agentState != AgentState.Unconscious) return;   // walked off, not struck down
            if (affectedAgent == _target || affectedAgent == _other)
            {
                if (_job.Kind == JobKind.Assassinate) Done("It is done. " + _job.WayOut);
                else if (_job.Kind == JobKind.Strongroom && affectedAgent == _target)
                {
                    if (!_keys && !_done && !_spoiled) { Tell("He goes down, and you take what he was carrying."); HaveKeys(); }
                }
                else if (!_keys) Spoiled("That was not the plan. There is nothing left to do here but leave.");
            }
            UpdateDoors();
        }

        private void OnAlarmRanOut(OnStealthMissionCounterFailedEvent e) { _alarmFailed = true; }

        public override InquiryData OnEndMissionRequest(out bool canLeave)
        {
            canLeave = true;
            if (Agent.Main == null || !Agent.Main.IsActive()) return null;
            if (Cornered)
            {
                canLeave = false;
                Tell(_done || _spoiled ? "They are right behind you! Shake them off first." : "Not while they are looking for you.");
                return null;
            }
            return new InquiryData(_done ? "Slip away?" : "Call it off?", _done ? (Alarmed ? "They are still searching, but not here. Go now." : "Nobody is after you. You can slip out now.") : "You have not done what you came for.",
                true, true, _done ? "Slip away" : "Call it off", "Stay", () => Mission.Current?.EndMission(), null);
        }

        protected override void OnEndMission()
        {
            Game.Current.EventManager.UnregisterEvent<OnStealthMissionCounterFailedEvent>(OnAlarmRanOut);
            foreach (LocationCharacter who in _placed) if (_place.ContainsCharacter(who)) _place.RemoveLocationCharacter(who);
            if (_atHome != null && _job.Target.IsAlive && !_home.ContainsCharacter(_atHome)) _home.AddCharacter(_atHome);
            Outcome outcome = _broken || !_ready ? Outcome.NoScene
                : _alarmFailed ? Outcome.Alarm
                : Agent.Main == null || !Agent.Main.IsActive() ? Outcome.KnockedOut
                : _done ? Outcome.Success
                : _spoiled ? Outcome.Spoiled : Outcome.GaveUp;
            NightWorkBehavior.Current?.MissionOver(_job, outcome, _sawPlayer.Any(g => g.IsActive()));
        }
    }
}
