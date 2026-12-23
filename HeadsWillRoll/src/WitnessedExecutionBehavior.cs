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
        private readonly LastWordsBehavior _lastWords;
        private Action<Hero, Hero, KillDetail, bool> _baseHeroKilled;
        private Action<Hero, Hero> _baseDeathMark;
        private Action<Clan, Hero, FeudDetail> _baseFeudChanged;
        private Action _baseUpdateCaptives;

        public WitnessedExecutionBehavior(SeveredHeadBehavior heads, KnowledgeBehavior knowledge, LastWordsBehavior lastWords)
        {
            _lastWords = lastWords;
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
                CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, (victim, killer, detail, show) =>
                {
                    if (detail == KillDetail.Executed && killer == Hero.MainHero) Report(victim, _heads.TakeHead(victim), _lastWords.TakeCurse(victim), false);
                });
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
                if (detail == KillDetail.Executed && killer == Hero.MainHero) Report(victim, _heads.TakeHead(victim), _lastWords.TakeCurse(victim), false);
                return;
            }

            // Executions ordered right after a battle were judged then, while the allies were still around.
            if (!_heads.TakeJudged(victim)) JudgeExecution(victim);
            if (victim.Clan.HasBloodFeudWithPlayer) victim.Clan.BloodFeudExecutionsReceivedCount++;
            // Any detail but Executed makes the base method do only its list clean-up.
            _baseHeroKilled(victim, killer, KillDetail.Lost, showNotification);
            Report(victim, _heads.TakeHead(victim), _lastWords.TakeCurse(victim), true);
        }

        /// <summary>Set by whoever wants to add to the report and show it themselves.</summary>
        public static List<string> Collect;

        /// <summary>One panel for everything that came of an execution.</summary>
        private void Report(Hero victim, List<string> head, string curse, bool judged)
        {
            if (Witnesses.Ignore) return;                  // a test scenario goes straight into a conversation
            var lines = new List<string>();
            if (judged && Collect == null) lines.Add(WhoKnows(victim));
            lines.Add(curse);
            lines.AddRange(head);
            if (Collect != null) Collect.AddRange(lines);
            else Panel.Show(Line("{=hwr_report}The execution of {VICTIM}", ("VICTIM", victim.Name.ToString())), lines);
        }

        private string WhoKnows(Hero victim)
        {
            string clan = victim.Clan.Name.ToString();
            if (victim.Clan.HasBloodFeudWithPlayer) return Line("{=hwr_report_feud}You have a blood feud with the {CLAN}.", ("CLAN", clan));
            ExecutionCase c = _knowledge.Case(victim.StringId);
            if (c == null) return "";
            string watching = string.Join(", ", c.Knows.Select(PendingWars.Find<Clan>).Where(k => k != null).Select(k => k.Name.ToString()));
            return watching == ""
                ? Line("{=hwr_report_secret}Nobody saw it, so there is no relation loss and no blood feud. Word may still reach the {CLAN} in time.", ("CLAN", clan))
                : Line("{=hwr_report_seen}The {CLAN} do not know it was you. These clans do: {WATCHING}.", ("CLAN", clan), ("WATCHING", watching));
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

        /// <summary>
        /// The "are you sure?" screen lists the game's usual penalties, in the middle and again on the execute button.
        /// Both are replaced with what will really happen, along with the victim's last words.
        /// </summary>
        private static void RewriteExecutionHint(SceneNotificationData data)
        {
            try
            {
                if (!(data is HeroExecutionSceneNotificationData execution) || !execution.IsPlayerExecutionPrompt) return;
                WitnessedExecutionBehavior self = Campaign.Current?.GetCampaignBehavior<WitnessedExecutionBehavior>();
                Hero victim = execution.Victim;
                if (self == null || victim?.Clan == null) return;

                PublicExecutionBehavior.Crowd crowd = PublicExecutionBehavior.Planned?.Victim == victim ? PublicExecutionBehavior.Planned : null;
                bool feud = victim.Clan.HasBloodFeudWithPlayer;
                List<KeyValuePair<Hero, int>> penalties = Witnesses.Penalties(victim);
                var lines = new List<string>();
                if (Settings.LastWords && victim.IsLord) lines.Add("\"" + self._lastWords.Quote(victim) + "\"");
                // During a feud the game's own text is right: nobody blames the player for this.
                if (feud) lines.Add(execution.DescriptionText?.ToString() ?? "");
                else lines.AddRange(Consequences(victim, penalties, crowd != null, penalties.Count > 0 || Witnesses.Find(victim).Any()));
                if (crowd != null)
                {
                    lines.Add(Line("{=hwr_on_crowd}- {SETTLEMENT}: security {SECURITY}, loyalty {LOYALTY}", ("SETTLEMENT", crowd.Town.Name.ToString()),
                        ("SECURITY", crowd.Security.ToString("+0;-0;0")), ("LOYALTY", crowd.Loyalty.ToString("+0;-0;0"))));
                }
                if (Settings.LastWords && victim.IsLord && LastWordsBehavior.WordsOf(victim) == Words.Curse) lines.Add(Line("{=hwr_on_curse}- The curse will unsettle your men"));
                if (LastWordsBehavior.HasOffer(victim)) lines.Add(Line("{=hwr_on_offer}- To hear the offer out, talk to {VICTIM} in your party screen first", ("VICTIM", victim.Name.ToString())));
                SetHint(execution, "DescriptionText", string.Join("\n", lines.Where(l => l != "")));

                if (feud) return;
                string hint = penalties.Count == 0
                    ? new TextObject(crowd != null ? "{=hwr_public_hint}Everyone will know it was you."
                        : "{=hwr_no_witness}No lords are here to witness this. Your relations will not suffer.").ToString()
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

        private static IEnumerable<string> Consequences(Hero victim, List<KeyValuePair<Hero, int>> penalties, bool isPublic, bool watched)
        {
            bool kinKnow = isPublic || penalties.Any(p => p.Key.Clan == victim.Clan);
            int others = penalties.Count(p => p.Key.Clan != victim.Clan && p.Value != 0);
            if (isPublic) yield return Line("{=hwr_on_public}- Everyone will know it was you");
            else if (!watched)
            {
                yield return Line("{=hwr_on_secret}- Nobody is here to see it: no relation loss and no blood feud");
                if (Settings.RumourDailyChance > 0f) yield return Line("{=hwr_on_rumour}- Your men may talk, and word may reach the {CLAN} in time", ("CLAN", victim.Clan.Name.ToString()));
            }
            if (kinKnow)
            {
                yield return Line("{=hwr_on_kin}- Hurts your reputation");
                yield return Line("{=hwr_on_feud}- Starts a blood feud with the {CLAN}", ("CLAN", victim.Clan.Name.ToString()));
                if (Settings.FeudAngersWholeMap) yield return Line("{=hwr_on_friends}- Severe relation loss with every clan friendly to the {CLAN}", ("CLAN", victim.Clan.Name.ToString()));
            }
            if (others > 0) yield return Line("{=hwr_on_others}- Relation loss with clans watching: {COUNT}", ("COUNT", others.ToString()));
            else if (!kinKnow && watched) yield return Line("{=hwr_on_shrug}- Those watching will not hold it against you");
        }

        private static string Line(string text, params (string Name, string Value)[] values) { return Panel.Line(text, values); }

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
