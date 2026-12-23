using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.SceneInformationPopupTypes;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace HeadsWillRoll
{
    /// <summary>Executions in front of a crowd, in the player's own towns and castles.</summary>
    public class PublicExecutionBehavior : CampaignBehaviorBase
    {
        private readonly KnowledgeBehavior _knowledge;
        private readonly Phrases _phrases = new Phrases();

        /// <summary>Set while the "are you sure?" screen for a public execution is being put together.</summary>
        public static Crowd Planned;

        public class Crowd
        {
            public Hero Victim;
            public Town Town;
            public int Security, Loyalty;
        }

        public PublicExecutionBehavior(KnowledgeBehavior knowledge) { _knowledge = knowledge; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
        }

        public override void SyncData(IDataStore store) { }

        private void AddMenus(CampaignGameStarter s)
        {
            foreach (string menu in new[] { "town", "castle" })
            {
                s.AddGameMenuOption(menu, "hwr_public_" + menu, "{=hwr_public}Hold a public execution", args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                    return Settings.PublicExecutions && Captives().Any();
                }, args => Choose(), false, 4);
            }
        }

        private static List<Hero> Captives()
        {
            Settlement here = Settlement.CurrentSettlement;
            if (here == null || !here.IsFortification || here.OwnerClan != Clan.PlayerClan || here.SiegeEvent != null) return new List<Hero>();
            return new[] { PartyBase.MainParty, here.Party }.SelectMany(p => p.PrisonRoster.GetTroopRoster())
                .Where(e => e.Character != null && e.Character.IsHero).Select(e => e.Character.HeroObject)
                .Where(h => h.IsAlive && h.IsLord && !h.IsChild && h.Clan != null && h.Clan != Clan.PlayerClan).Distinct().ToList();
        }

        public static Crowd Judge(Hero victim, Town town)
        {
            IFaction ours = town.MapFaction, theirs = victim.MapFaction;
            Verdict.Crowd(victim.GetTraitLevel(DefaultTraits.Mercy) + victim.GetTraitLevel(DefaultTraits.Honor),
                ours != null && theirs != null && ours.IsAtWarWith(theirs), victim.Culture == town.Culture,
                HeadRecord.RankOf(victim), Cultures.Leniency(town.Culture?.StringId), out int security, out int loyalty);
            return new Crowd { Victim = victim, Town = town, Security = security, Loyalty = loyalty };
        }

        private static string Signed(int n) { return n > 0 ? "+" + n : n.ToString(); }

        private void Choose()
        {
            Town town = Settlement.CurrentSettlement.Town;
            List<InquiryElement> options = Captives().Select(h =>
            {
                Crowd c = Judge(h, town);
                var title = new TextObject("{=hwr_public_option}{VICTIM} (security {SECURITY}, loyalty {LOYALTY})");
                title.SetTextVariable("VICTIM", h.Name);
                title.SetTextVariable("SECURITY", Signed(c.Security));
                title.SetTextVariable("LOYALTY", Signed(c.Loyalty));
                return new InquiryElement(h, title.ToString(), null);
            }).ToList();
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(
                new TextObject("{=hwr_public}Hold a public execution").ToString(),
                new TextObject("{=hwr_public_about}The people fear a lord who does this. Whether they love you for it depends on who dies: they cheer for the end of cruel enemies and mourn honourable lords and their own countrymen. Everyone will know it was you, and the victim's family will start a blood feud.").ToString(),
                options, true, 1, 1,
                new TextObject("{=hwr_public_yes}Fetch the headsman").ToString(), new TextObject("{=hwr_spike_no}Not now").ToString(),
                chosen => Prompt(chosen.FirstOrDefault()?.Identifier as Hero, town), null), true);
        }

        public void Prompt(Hero victim, Town town)
        {
            if (victim == null || !victim.IsAlive) return;
            Crowd crowd = Judge(victim, town);
            Planned = crowd;
            try { MBInformationManager.ShowSceneNotification(HeroExecutionSceneNotificationData.CreateForPlayerExecutingHero(victim, () => Carry(crowd))); }
            finally { Planned = null; }
        }

        public void Carry(Crowd crowd)
        {
            try
            {
                Hero victim = crowd.Victim;
                if (!victim.IsAlive) return;
                Clan family = victim.Clan;                    // read now: the clan may not survive its last member
                var told = new List<string>();
                WitnessedExecutionBehavior.Collect = told;
                try { KillCharacterAction.ApplyByExecution(victim, Hero.MainHero, true, true); }
                finally { WitnessedExecutionBehavior.Collect = null; }
                if (victim.IsAlive) return;
                _knowledge.MakePublic(victim.StringId);
                WitnessedExecutionBehavior.StartFeud(family, victim);

                crowd.Town.Security += crowd.Security;
                crowd.Town.Loyalty += crowd.Loyalty;
                int mood = crowd.Loyalty > 0 ? 2 : crowd.Loyalty < 0 ? -2 : 0;
                if (mood != 0)
                {
                    foreach (Hero notable in crowd.Town.Settlement.Notables.ToList()) ChangeRelationAction.ApplyPlayerRelation(notable, mood, true, false);
                }

                _phrases.NewRound();
                var text = new TextObject("{=!}" + _phrases.Pick(mood > 0 ? "crowd_cheer" : mood < 0 ? "crowd_angry" : "crowd_silent", When.Always));
                text.SetTextVariable("VICTIM", victim.Name);
                text.SetTextVariable("SETTLEMENT", crowd.Town.Name);
                told.Insert(0, text.ToString());
                told.Insert(1, Panel.Line("{=hwr_public_effect}{SETTLEMENT}: security {SECURITY}, loyalty {LOYALTY}.", ("SETTLEMENT", crowd.Town.Name.ToString()),
                    ("SECURITY", Signed(crowd.Security)), ("LOYALTY", Signed(crowd.Loyalty)))
                    + (mood == 0 ? "" : " " + Panel.Line("{=hwr_public_notables}Relation with the notables here: {CHANGE}.", ("CHANGE", Signed(mood)))));
                told.Insert(2, family.HasBloodFeudWithPlayer ? Panel.Line("{=hwr_public_known}Everyone knows it was you. You have a blood feud with the {CLAN}.", ("CLAN", family.Name.ToString()))
                    : Panel.Line("{=hwr_public_known_only}Everyone knows it was you."));
                Panel.Show(Panel.Line("{=hwr_public_panel}The public execution of {VICTIM}", ("VICTIM", victim.Name.ToString())), told);
                if (Campaign.Current.CurrentMenuContext != null) Campaign.Current.GameMenuManager.RefreshMenuOptions(Campaign.Current.CurrentMenuContext);
            }
            catch (Exception e)
            {
                Log.Error("holding a public execution", e);
            }
        }
    }
}
