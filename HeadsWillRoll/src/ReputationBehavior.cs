using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace HeadsWillRoll
{
    /// <summary>
    /// The player's name for taking heads. Only executions somebody knows about count: 1 is the Headsman, 2 the Butcher.
    /// </summary>
    public class ReputationBehavior : CampaignBehaviorBase
    {
        private readonly KnowledgeBehavior _knowledge;
        private readonly Phrases _phrases = new Phrases();
        private int _announced;

        public ReputationBehavior(KnowledgeBehavior knowledge) { _knowledge = knowledge; }

        public int Level { get { return Verdict.Notoriety(_knowledge.KnownKills, Settings.HeadsmanAt, Settings.ButcherAt); } }

        public static TextObject TitleOf(int level)
        {
            return level >= 2 ? new TextObject("{=hwr_butcher}the Butcher") : new TextObject("{=hwr_headsman}the Headsman");
        }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Announce);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
            CampaignEvents.ConversationEnded.AddNonSerializedListener(this, _ => { Log.ConversationOver(); Panel.ConversationOver(); });
        }

        public override void SyncData(IDataStore store) { store.SyncData("hwr_title", ref _announced); }

        public void Announce()
        {
            int level = Level;
            if (level <= _announced) return;
            _announced = level;
            _phrases.NewRound();
            var text = new TextObject("{=!}" + _phrases.Pick(level >= 2 ? "title_butcher" : "title_headsman", When.Always));
            text.SetTextVariable("PLAYER", Hero.MainHero.Name);
            Panel.Show(Panel.Line("{=hwr_title_panel}{PLAYER} {TITLE}", ("PLAYER", Hero.MainHero.Name.ToString()), ("TITLE", TitleOf(level).ToString())), new[]
            {
                text.ToString(),
                Panel.Line("{=hwr_title_why}Executions people know about: {COUNT}. The ones you kept secret do not count.", ("COUNT", _knowledge.KnownKills.ToString())),
                Panel.Line("{=hwr_title_deals}- Honourable lords of other realms may refuse to deal with you, unless they already like you"),
                Panel.Line("{=hwr_title_yield}- Weak enemies you catch alone may surrender without a fight")
            });
        }

        private void AddDialogs(CampaignGameStarter s)
        {
            // Both answer lines the game already has, so they need a higher priority than the usual reply.
            s.AddDialogLine("hwr_refuse", "lord_politics_request", "lord_pretalk", "{=!}{HWR_REFUSE}[if:convo_stern][ib:closed]",
                () => Refuses(Hero.OneToOneConversationHero) && Say("HWR_REFUSE", "refuse"), null, 200);
            s.AddDialogLine("hwr_yield", "player_threatens_enemy_lord", "close_window", "{=!}{HWR_YIELD}[if:convo_shocked][ib:nervous]",
                () => Yields(Hero.OneToOneConversationHero) && Say("HWR_YIELD", "yield"),
                () => Campaign.Current.ConversationManager.ConversationEndOneShot += Yield, 200);
        }

        private bool Say(string slot, string id)
        {
            var text = new TextObject("{=!}" + _phrases.Pick(id, Cultures.Mood(Hero.OneToOneConversationHero)));
            text.SetTextVariable("PLAYER", Hero.MainHero.Name);
            text.SetTextVariable("TITLE", TitleOf(Level));
            MBTextManager.SetTextVariable(slot, text);
            return true;
        }

        /// <summary>
        /// Honourable lords of other realms will not deal with the player, unless they already like them. Never in wartime
        /// and never in the player's own realm, so making peace and leaving a kingdom's service always stay possible.
        /// </summary>
        private bool Refuses(Hero h)
        {
            if (h == null || !h.IsLord || h.IsPrisoner || h.MapFaction == null || Hero.MainHero.MapFaction == null || h.Clan == Clan.PlayerClan) return false;
            if (h.MapFaction == Hero.MainHero.MapFaction || h.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) return false;
            return Verdict.RefusesDeals(Level, h.GetTraitLevel(DefaultTraits.Honor), h.GetRelation(Hero.MainHero));
        }

        /// <summary>A lord caught alone and badly outnumbered may give up rather than risk that axe.</summary>
        private bool Yields(Hero h)
        {
            MobileParty party = PlayerEncounter.EncounteredMobileParty;
            if (Level == 0 || h == null || party == null || party.LeaderHero != h || party.Army != null || party.SiegeEvent != null
                || PlayerEncounter.EncounterSettlement != null || PlayerEncounter.Battle != null || party.MapEvent != null
                || MobileParty.MainParty.MapEvent != null || MobileParty.MainParty.IsCurrentlyAtSea) return false;
            float theirs = Math.Max(1f, party.Party.EstimatedStrength);
            return Verdict.Yields(Level, PartyBase.MainParty.EstimatedStrength / theirs, h.GetTraitLevel(DefaultTraits.Valor), h.GetTraitLevel(DefaultTraits.Honor));
        }

        /// <summary>The same steps the game takes when bandits give up without a fight.</summary>
        private static void Yield()
        {
            try
            {
                if (PlayerEncounter.Current == null) return;
                if (PlayerEncounter.Battle == null) PlayerEncounter.StartBattle();
                PlayerEncounter.Battle.SetOverrideWinner(PlayerEncounter.Battle.PlayerSide);
                PlayerEncounter.EnemySurrender = true;
            }
            catch (Exception e)
            {
                Log.Error("accepting a surrender", e);
            }
        }
    }
}
