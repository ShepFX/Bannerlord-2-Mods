using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.SceneInformationPopupTypes;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using KillDetail = TaleWorlds.CampaignSystem.Actions.KillCharacterAction.KillCharacterActionDetail;

namespace HeadsWillRoll
{
    public enum Words { Curse, Beg, Ransom, Secret }

    /// <summary>What a captive lord says when the axe comes out, and the bargains some of them offer.</summary>
    public class LastWordsBehavior : CampaignBehaviorBase
    {
        private const int SecretsLastDays = 84;
        private readonly Phrases _phrases = new Phrases();
        private List<string> _secrets = new List<string>();   // "clan leader|last day": easier to blame
        private Hero _toExecute;
        private bool _curseComing;
        private Hero _secretAbout;
        private int _purse;

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
            CampaignEvents.TickEvent.AddNonSerializedListener(this, Tick);
            CampaignEvents.BeforeHeroKilledEvent.AddNonSerializedListener(this, BeforeKilled);
        }

        public override void SyncData(IDataStore store)
        {
            store.SyncData("hwr_secrets", ref _secrets);
            _secrets = _secrets ?? new List<string>();
        }

        // ---- What they say -----------------------------------------------------------------------------------

        /// <summary>Decided by who they are, so asking twice gives the same answer.</summary>
        public static Words WordsOf(Hero h)
        {
            return Verdict.LastWords(h.GetTraitLevel(DefaultTraits.Valor), h.GetTraitLevel(DefaultTraits.Honor),
                h.GetTraitLevel(DefaultTraits.Calculating), RansomOf(h) > 0, Verdict.Seed(h.StringId));
        }

        private static Hero PayerOf(Hero h) { return h.Clan?.Leader != null && h.Clan.Leader.IsAlive ? h.Clan.Leader : h; }

        /// <summary>Half as much again as a ransom broker would pay, if the family has it.</summary>
        private static int RansomOf(Hero h)
        {
            int price = (int)(Campaign.Current.Models.RansomValueCalculationModel.PrisonerRansomValue(h.CharacterObject, Hero.MainHero) * 1.5f);
            int offer = Math.Min(price, PayerOf(h).Gold);
            return offer < 500 ? 0 : offer;
        }

        /// <summary>The words shown on the "are you sure?" screen.</summary>
        public string Quote(Hero victim)
        {
            return Say("lw_" + WordsOf(victim).ToString().ToLowerInvariant(), victim).ToString();
        }

        public static bool HasOffer(Hero victim)
        {
            return CanBeAsked(victim) && (WordsOf(victim) == Words.Ransom || WordsOf(victim) == Words.Secret);
        }

        private static bool CanBeAsked(Hero h)
        {
            return Settings.LastWords && h != null && h.IsLord && !h.IsChild && h.IsPrisoner && h.Clan != null && h.Clan != Clan.PlayerClan
                   && h.PartyBelongedToAsPrisoner == PartyBase.MainParty && MobileParty.MainParty.MapEvent == null;
        }

        private TextObject Say(string id, Hero victim)
        {
            var text = new TextObject("{=!}" + _phrases.Pick(id, Cultures.Mood(victim)));
            text.SetTextVariable("VICTIM", victim.Name);
            text.SetTextVariable("CLAN", victim.Clan?.Name ?? victim.Name);
            text.SetTextVariable("PLAYER", Hero.MainHero.Name);
            text.SetTextVariable("GOLD", RansomOf(victim));
            text.SetTextVariable("CULPRIT", _secretAbout?.Name ?? victim.Name);
            text.SetTextVariable("PURSE", _purse);
            return text;
        }

        // ---- The conversation ----------------------------------------------------------------------------------

        private void AddDialogs(CampaignGameStarter s)
        {
            Player(s, "lw_ask", "hero_main_options", "hwr_lw", () => CanBeAsked(Hero.OneToOneConversationHero) && _toExecute == null, () => _phrases.NewRound());
            Npc(s, "lw_curse", "hwr_lw", "hwr_lw_choice", "[if:convo_furious][ib:aggressive]", () => Is(Words.Curse));
            Npc(s, "lw_beg", "hwr_lw", "hwr_lw_choice", "[if:convo_shocked][ib:nervous]", () => Is(Words.Beg));
            Npc(s, "lw_ransom", "hwr_lw", "hwr_lw_choice", "[if:convo_thinking]", () => Is(Words.Ransom));
            Npc(s, "lw_secret", "hwr_lw", "hwr_lw_choice", "[if:convo_calm_friendly][ib:closed]", () => Is(Words.Secret));

            Player(s, "lw_accept", "hwr_lw_choice", "hwr_lw_freed", () => Is(Words.Ransom), null);
            Player(s, "lw_hear", "hwr_lw_choice", "hwr_lw_told", () => Is(Words.Secret), PrepareSecret);
            Player(s, "lw_spare", "hwr_lw_choice", "hwr_lw_freed", () => Is(Words.Curse) || Is(Words.Beg), null);
            Player(s, "lw_kill", "hwr_lw_choice", "close_window", null, Doom);
            Player(s, "lw_later", "hwr_lw_choice", "lord_pretalk", null, null);

            Npc(s, "lw_told", "hwr_lw_told", "hwr_lw_after", "[if:convo_thinking]", () => _secretAbout != null, TakeSecret);
            Npc(s, "lw_told_purse", "hwr_lw_told", "hwr_lw_after", "[if:convo_thinking]", () => _secretAbout == null, TakeSecret);
            Player(s, "lw_keepword", "hwr_lw_after", "hwr_lw_freed", null, null);
            Player(s, "lw_breakword", "hwr_lw_after", "close_window", null, BreakWord);

            Npc(s, "lw_freed", "hwr_lw_freed", "close_window", "[if:convo_grateful]", null, SetFree);
        }

        private static bool Is(Words w) { Hero h = Hero.OneToOneConversationHero; return h != null && WordsOf(h) == w; }

        private void Player(CampaignGameStarter s, string id, string from, string to, Func<bool> when, Action then)
        {
            string slot = "HWR_" + id.ToUpperInvariant();
            s.AddPlayerLine("hwr_" + id, from, to, "{=!}{" + slot + "}", () => (when == null || when()) && Set(slot, id), () => Safely(then));
        }

        private void Npc(CampaignGameStarter s, string id, string from, string to, string mood, Func<bool> when, Action then = null)
        {
            s.AddDialogLine("hwr_" + id, from, to, "{=!}{HWR_SAY}" + mood, () => (when == null || when()) && Set("HWR_SAY", id), () => Safely(then));
        }

        private bool Set(string slot, string id)
        {
            if (Hero.OneToOneConversationHero == null) return false;
            MBTextManager.SetTextVariable(slot, Say(id, Hero.OneToOneConversationHero));
            return true;
        }

        private static void Safely(Action then)
        {
            try { then?.Invoke(); }
            catch (Exception e) { Log.Error("dealing with a captive", e); }
        }

        // ---- The bargains --------------------------------------------------------------------------------------

        private void SetFree()
        {
            Hero h = Hero.OneToOneConversationHero;
            if (h == null || !h.IsPrisoner) return;
            Words words = WordsOf(h);
            int gold = words == Words.Ransom ? RansomOf(h) : 0;
            if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(PayerOf(h), Hero.MainHero, gold);
            EndCaptivityAction.ApplyByReleasedByChoice(h, Hero.MainHero);
            // Mercy that was paid for earns no thanks; mercy shown to someone who spat at you earns the most.
            int thanks = words == Words.Curse ? 15 : words == Words.Beg ? 10 : words == Words.Secret ? 4 : 0;
            if (thanks > 0) ChangeRelationAction.ApplyPlayerRelation(h, thanks);
            if (words == Words.Curse || words == Words.Beg) TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Mercy, 100);
            if (PlayerEncounter.Current != null) PlayerEncounter.LeaveEncounter = true;
        }

        private void PrepareSecret()
        {
            Hero h = Hero.OneToOneConversationHero;
            int seed = Verdict.Seed(h.StringId);
            // Something shameful about a rival you know, or failing that, where the silver is buried.
            List<Hero> rivals = Clan.All.Where(c => !c.IsEliminated && !c.IsBanditFaction && c != Clan.PlayerClan && c != h.Clan && c.Leader != null
                                                    && c.Leader.IsAlive && c.Leader.IsLord && c.Leader.HasMet && !Blackmailed(c.Leader))
                .Select(c => c.Leader).OrderByDescending(l => l.MapFaction == h.MapFaction).ThenBy(l => l.StringId).ToList();
            _secretAbout = rivals.FirstOrDefault();
            _purse = _secretAbout != null ? 0 : 3000 + seed % 5 * 1000;
        }

        private void TakeSecret()
        {
            if (_secretAbout != null)
            {
                _secrets.Add(_secretAbout.StringId + "|" + (KnowledgeBehavior.Today + SecretsLastDays));
                var text = new TextObject("{=hwr_secret}You know something damning about {CULPRIT}. Blaming them for a killing will be easier for the next {DAYS} days.");
                text.SetTextVariable("CULPRIT", _secretAbout.Name);
                text.SetTextVariable("DAYS", SecretsLastDays);
                Log.Info(text.ToString());
            }
            else if (_purse > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, _purse);
            _purse = 0;
        }

        /// <summary>The player knows something that makes this lord an easier scapegoat.</summary>
        public bool Blackmailed(Hero h)
        {
            return h != null && _secrets.Any(x =>
            {
                string[] p = x.Split('|');
                return p.Length == 2 && p[0] == h.StringId && int.TryParse(p[1], out int last) && last >= KnowledgeBehavior.Today;
            });
        }

        private void BreakWord()
        {
            TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, -100);
            Doom();
        }

        // ---- The axe ---------------------------------------------------------------------------------------------

        private void Doom() { _toExecute = Hero.OneToOneConversationHero; }

        /// <summary>
        /// The execution scene waits until the player is back on the map. Captives are usually spoken to from the party
        /// screen, which keeps its own copy of the prisoners and must not have one die behind its back.
        /// </summary>
        private void Tick(float dt)
        {
            if (_toExecute == null || Campaign.Current.ConversationManager.IsConversationInProgress
                || !(Game.Current.GameStateManager.ActiveState is MapState) || MBInformationManager.GetIsAnySceneNotificationActive() == true) return;
            Hero victim = _toExecute;
            _toExecute = null;
            if (victim.IsAlive && victim.IsPrisoner && victim.PartyBelongedToAsPrisoner == PartyBase.MainParty)
                MBInformationManager.ShowSceneNotification(HeroExecutionSceneNotificationData.CreateForPlayerExecutingHero(victim, null));
        }

        private void BeforeKilled(Hero victim, Hero killer, KillDetail detail, bool showNotification)
        {
            _curseComing = Settings.LastWords && detail == KillDetail.Executed && killer != null && killer == Hero.MainHero && victim.IsLord && WordsOf(victim) == Words.Curse;
        }

        /// <summary>The victim's curse takes hold. Returns what to tell the player, or null if there was none.</summary>
        public string TakeCurse(Hero victim)
        {
            if (!_curseComing) return null;
            _curseComing = false;
            if (MobileParty.MainParty == null || Settings.CurseMorale <= 0f) return null;
            MobileParty.MainParty.RecentEventsMorale -= Settings.CurseMorale;
            _phrases.NewRound();
            return Say("curse_felt", victim) + " " + Panel.Line("{=hwr_curse_effect}Party morale: -{MORALE}.", ("MORALE", Settings.CurseMorale.ToString("0.#")));
        }
    }
}
