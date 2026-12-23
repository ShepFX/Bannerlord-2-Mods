using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.MapNotificationTypes;
using TaleWorlds.CampaignSystem.SceneInformationPopupTypes;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using KillDetail = TaleWorlds.CampaignSystem.Actions.KillCharacterAction.KillCharacterActionDetail;
using FeudDetail = TaleWorlds.CampaignSystem.Actions.ChangeBloodFeudStateAction.ChangeBloodFeudActionDetail;

namespace HeadsWillRoll
{
    /// <summary>
    /// The game's own execution behaviour with one change: when the player executes someone, only lords who
    /// saw it react. Everything else (feuds started by the AI, ransom broker, captured relatives) is untouched.
    /// </summary>
    public class WitnessedExecutionBehavior : ExecutionCampaignBehavior
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        private readonly SeveredHeadBehavior _heads;
        private readonly KnowledgeBehavior _knowledge;
        private Action<Hero, Hero, KillDetail, bool> _baseHeroKilled;
        private Action<Hero, Hero> _baseDeathMark;
        private Action<Clan, Hero, FeudDetail> _baseFeudChanged;
        private Action _baseUpdateCaptives;

        public WitnessedExecutionBehavior(SeveredHeadBehavior heads, KnowledgeBehavior knowledge)
        {
            _heads = heads;
            _knowledge = knowledge;
            // Save under the original name, so saves still load the game's own data with or without this mod.
            typeof(CampaignBehaviorBase).GetField("StringId")?.SetValue(this, nameof(ExecutionCampaignBehavior));
        }

        public override void RegisterEvents()
        {
            base.RegisterEvents();
            if (!BindBase())
            {
                Log.Info("[Heads Will Roll] This game version is not supported: executions keep their normal penalties.");
                return;
            }
            CampaignEvents.HeroKilledEvent.ClearListeners(this);
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, OnKilled);
            CampaignEvents.OnDeathMarkAddedEvent.ClearListeners(this);
            CampaignEvents.OnDeathMarkAddedEvent.AddNonSerializedListener(this, OnDeathMark);
            CampaignEvents.OnBloodFeudStateChangedEvent.ClearListeners(this);
            CampaignEvents.OnBloodFeudStateChangedEvent.AddNonSerializedListener(this, OnFeudChanged);

            MBInformationManager.OnShowSceneNotification -= RewriteExecutionHint;
            MBInformationManager.OnShowSceneNotification += RewriteExecutionHint;
        }

        public bool BindBase()
        {
            _baseHeroKilled = Bind<Action<Hero, Hero, KillDetail, bool>>("OnHeroKilled");
            _baseDeathMark = Bind<Action<Hero, Hero>>("OnDeathMarkAdded");
            _baseFeudChanged = Bind<Action<Clan, Hero, FeudDetail>>("OnBloodFeudStateChanged");
            _baseUpdateCaptives = Bind<Action>("UpdateAllPlayerClanMemberExecutionStates");
            return _baseHeroKilled != null && _baseDeathMark != null && _baseFeudChanged != null && _baseUpdateCaptives != null;
        }

        private T Bind<T>(string method) where T : Delegate
        {
            MethodInfo info = typeof(ExecutionCampaignBehavior).GetMethod(method, Private);
            return info == null ? null : (T)Delegate.CreateDelegate(typeof(T), this, info, false);
        }

        private void OnKilled(Hero victim, Hero killer, KillDetail detail, bool showNotification)
        {
            if (detail != KillDetail.Executed || killer != Hero.MainHero || victim.Clan == null || killer.Clan == null)
            {
                _baseHeroKilled(victim, killer, detail, showNotification);
                return;
            }

            // Executions ordered right after a battle were judged then, while the allies were still around.
            if (!_heads.TakeJudged(victim)) JudgeExecution(victim);
            if (victim.Clan.HasBloodFeudWithPlayer) victim.Clan.BloodFeudExecutionsReceivedCount++;
            // Any detail but Executed makes the base method do only its list clean-up.
            _baseHeroKilled(victim, killer, KillDetail.Lost, showNotification);
        }

        private void OnDeathMark(Hero victim, Hero killer)
        {
            if (victim.DeathMark != KillDetail.ExecutionAfterMapEvent || killer != Hero.MainHero)
            {
                _baseDeathMark(victim, killer);
                return;
            }
            _baseDeathMark(victim, null);   // queues the execution without starting the feud
            JudgeExecution(victim);
            _heads.MarkJudged(victim);
        }

        private void JudgeExecution(Hero victim)
        {
            try
            {
                _knowledge.Open(victim, Witnesses.Find(victim).Select(h => h.Clan));
                bool kinSaw = false;
                foreach (KeyValuePair<Hero, int> p in Witnesses.Penalties(victim))
                {
                    if (p.Key.Clan == victim.Clan) kinSaw = true;
                    else if (p.Value != 0) ChangeRelationAction.ApplyPlayerRelation(p.Key, p.Value);
                }
                if (kinSaw) StartFeud(victim.Clan, victim);
            }
            catch (Exception e)
            {
                Log.Error("judging an execution", e);
            }
        }

        /// <summary>The victim's own family has found out.</summary>
        public static void StartFeud(Clan clan, Hero victim)
        {
            if (clan == null || clan.IsEliminated || clan.Leader == null || clan.HasBloodFeudWithPlayer) return;
            ChangeBloodFeudStateAction.StartBloodFeudWithClanByPlayerExecutingAHero(clan, victim);
            if (victim != null) TraitLevelingHelper.OnBloodFeudStarted(victim);
        }

        private void OnFeudChanged(Clan clan, Hero victim, FeudDetail detail)
        {
            bool byPlayer = detail == FeudDetail.StartedByPlayerExecuteAHero;
            if (!byPlayer || (Settings.FeudAngersWholeMap && victim?.Clan != null))
            {
                _baseFeudChanged(clan, victim, detail);
                return;
            }
            // Same as the game's version, minus the fine with every friendly clan on the map.
            var text = new TextObject("{=3RvhG1HN}You have started a blood feud with the {CLAN}.");
            text.SetTextVariable("CLAN", clan.Name);
            Campaign.Current.CampaignInformationManager.NewMapNoticeAdded(new BloodFeudStartedMapNotification(text));
            ChangeRelationAction.SetRelationBetweenHeroes(Clan.PlayerClan.Leader, clan.Leader, Campaign.Current.Models.DiplomacyModel.MinRelationLimit);
            _baseUpdateCaptives();
        }

        /// <summary>The "are you sure?" screen lists the vanilla penalties; show the real ones instead.</summary>
        private static void RewriteExecutionHint(SceneNotificationData data)
        {
            try
            {
                if (!(data is HeroExecutionSceneNotificationData execution) || !execution.IsPlayerExecutionPrompt
                    || Campaign.Current?.GetCampaignBehavior<WitnessedExecutionBehavior>() == null) return;
                Hero victim = execution.Victim;
                if (victim?.Clan == null || victim.Clan.HasBloodFeudWithPlayer) return;

                List<KeyValuePair<Hero, int>> penalties = Witnesses.Penalties(victim);
                string hint = penalties.Count == 0
                    ? new TextObject("{=hwr_no_witness}No lords are here to witness this. Your relations will not suffer.").ToString()
                    : new TextObject("{=hwr_witnesses}Witnesses:").ToString() + "\n" + string.Join("\n", penalties.Select(p =>
                        p.Key.Name + " (" + p.Key.Clan.Name + "): " + (p.Key.Clan == victim.Clan
                            ? new TextObject("{=hwr_feud}blood feud").ToString() : p.Value.ToString())));
                SetHint(execution, "AffirmativeHintText", hint);
                SetHint(execution, "AffirmativeHintTextExtended", hint);
            }
            catch (Exception e)
            {
                Log.Error("listing witnesses", e);
            }
        }

        public static FieldInfo HintField(string property)
        {
            return typeof(HeroExecutionSceneNotificationData).GetField("<" + property + ">k__BackingField", Private);
        }

        private static void SetHint(object data, string property, string text)
        {
            HintField(property)?.SetValue(data, new TextObject("{=!}" + text));
        }
    }
}
