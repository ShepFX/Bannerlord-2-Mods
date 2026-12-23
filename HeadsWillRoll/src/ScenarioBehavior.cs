using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace HeadsWillRoll
{
    /// <summary>
    /// Ready-made situations for trying the mod out. Off unless TestScenarios is true in settings.xml.
    /// Everything here really happens to the campaign: lords die, relations change, land changes hands.
    /// </summary>
    public class ScenarioBehavior : CampaignBehaviorBase
    {
        private readonly SeveredHeadBehavior _heads;
        private readonly KnowledgeBehavior _knowledge;
        private readonly ReputationBehavior _reputation;

        public ScenarioBehavior(SeveredHeadBehavior heads, KnowledgeBehavior knowledge, ReputationBehavior reputation)
        {
            _reputation = reputation;
            _heads = heads;
            _knowledge = knowledge;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
        }

        public override void SyncData(IDataStore store) { }

        private void AddMenus(CampaignGameStarter s)
        {
            foreach (string menu in new[] { "town", "castle", "village" })
            {
                s.AddGameMenuOption(menu, "hwr_test_" + menu, "Heads Will Roll: test scenarios", args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                    return Settings.TestScenarios && Settlement.CurrentSettlement != null;
                }, args => Choose(), false, 0);
            }
        }

        private void Choose()
        {
            bool fort = Settlement.CurrentSettlement.IsFortification;
            var options = new List<InquiryElement>
            {
                Option("Execution: get two captive lords", (Action)Captives, "Puts two lords in your prisoners. Execute them from the party screen."),
                Option("Talk to the victim's enemy", (Action)Enemy, "Should be delighted and like you more."),
                Option("Talk to the victim's family", (Action)Family, "Try owning up, blaming someone else, or burial."),
                Option("Talk to the victim's family during a blood feud", (Action)Feud, "Burial may end the feud."),
                Option("Talk to the victim's ruler", (Action)Ruler, "Owning up should start a war once you leave."),
                Option("Collect a bounty", (Action)CollectBounty, "Ask about prices on heads, then show the head to be paid."),
                new InquiryElement((Action)Spike, "Take over this place and get a head to spike", null, fort, fort ? "Then use 'Mount a head on the walls' in this menu." : "Towns and castles only."),
                Option("Last words: capture one lord of each kind", (Action)EachKind, "Curse, beg, ransom and secret. Talk to them from the party screen."),
                new InquiryElement((Action)Public, "Take over this place and hold a public execution", null, fort, fort ? "Then use 'Hold a public execution' in this menu." : "Towns and castles only."),
                Option("Become notorious", (Action)Notorious, "First time: the Headsman. Second time: the Butcher. Honourable lords stop dealing with you and weak enemies may give up."),
                Option("Make a rumour leak now", (Action)Rumour, "Kills a lord in secret, then lets the family hear of it.")
            };
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData("Heads Will Roll: test scenarios",
                "Use a spare save! These really change your campaign: a lord dies in most of them. The conversations open by themselves; choose the line about the sack.",
                options, true, 1, 1, "Start", "Cancel", chosen => Run(chosen.FirstOrDefault()?.Identifier as Action), null), true);
        }

        private static InquiryElement Option(string title, Action run, string hint) { return new InquiryElement(run, title, null, true, hint); }

        private static void Run(Action scenario)
        {
            if (scenario == null) return;
            try { scenario(); }
            catch (Exception e) { Log.Error("setting up a scenario", e); }
        }

        // ---- The scenarios

        private void Captives()
        {
            List<Hero> lords = Victims().Take(2).ToList();
            if (lords.Count == 0) { Nobody(); return; }
            foreach (Hero h in lords) TakePrisonerAction.Apply(PartyBase.MainParty, h);
            Log.Info("Captured: " + string.Join(", ", lords.Select(h => h.Name.ToString())) + ". Open the party screen and hover over execute to see who would witness it.");
        }

        private void Enemy()
        {
            Hero victim = Victim();
            Hero enemy = victim == null ? null : Leaders().FirstOrDefault(h => h.MapFaction != victim.MapFaction);
            if (enemy == null) { Nobody(); return; }
            ChangeRelationAction.SetRelationBetweenHeroes(enemy, victim.Clan.Leader, -60, false);
            if (Behead(victim)) Talk(enemy);
        }

        private void Family()
        {
            Hero victim = Victim();
            if (victim == null) { Nobody(); return; }
            Hero head = victim.Clan.Leader;
            foreach (Hero h in Leaders().Take(8)) h.SetHasMet();       // people to put the blame on
            if (Behead(victim)) Talk(head);
        }

        private void Feud()
        {
            Hero victim = Victim();
            if (victim == null) { Nobody(); return; }
            Hero head = victim.Clan.Leader;
            if (!Behead(victim)) return;
            _knowledge.Tell(head.Clan, victim.StringId);
            WitnessedExecutionBehavior.StartFeud(head.Clan, victim);
            Talk(head);
        }

        private void Ruler()
        {
            Hero victim = Victims().FirstOrDefault(v => v.Clan.Kingdom?.Leader != null && v.Clan.Kingdom.RulingClan != v.Clan && Free(v.Clan.Kingdom.Leader));
            if (victim == null) { Nobody(); return; }
            Hero ruler = victim.Clan.Kingdom.Leader;
            ChangeRelationAction.SetRelationBetweenHeroes(ruler, victim.Clan.Leader, 40, false);
            if (Behead(victim)) Talk(ruler);
        }

        private void CollectBounty()
        {
            Hero victim = Victim();
            Hero payer = victim == null ? null : Leaders().FirstOrDefault(h => h.IsKingdomLeader && h.MapFaction != victim.MapFaction);
            if (payer == null) { Nobody(); return; }
            _heads.Bounties.Place((Kingdom)payer.MapFaction, victim);
            if (Behead(victim)) Talk(payer);
        }

        private void Spike()
        {
            Settlement here = Settlement.CurrentSettlement;
            Hero victim = Victim();
            if (victim == null) { Nobody(); return; }
            if (here.OwnerClan != Clan.PlayerClan) ChangeOwnerOfSettlementAction.ApplyByGift(here, Hero.MainHero);
            if (!Behead(victim)) return;
            Log.Info(here.Name + " is yours. Choose 'Mount a head on the walls'. If you cannot see it, leave and come back in.");
            if (Campaign.Current.CurrentMenuContext != null) Campaign.Current.GameMenuManager.RefreshMenuOptions(Campaign.Current.CurrentMenuContext);
        }

        private void EachKind()
        {
            List<Hero> lords = Victims().GroupBy(LastWordsBehavior.WordsOf).Select(g => g.First()).ToList();
            if (lords.Count == 0) { Nobody(); return; }
            foreach (Hero h in lords) TakePrisonerAction.Apply(PartyBase.MainParty, h);
            Log.Info("Captured: " + string.Join(", ", lords.Select(h => h.Name + " (" + LastWordsBehavior.WordsOf(h) + ")")) + ". Talk to them from the party screen.");
        }

        private void Public()
        {
            Settlement here = Settlement.CurrentSettlement;
            if (here.OwnerClan != Clan.PlayerClan) ChangeOwnerOfSettlementAction.ApplyByGift(here, Hero.MainHero);
            Captives();
            Log.Info(here.Name + " is yours. Choose 'Hold a public execution'. If you cannot see it, leave and come back in.");
            if (Campaign.Current.CurrentMenuContext != null) Campaign.Current.GameMenuManager.RefreshMenuOptions(Campaign.Current.CurrentMenuContext);
        }

        private void Notorious()
        {
            _knowledge.Pretend(Math.Max(1, (_reputation.Level == 0 ? Settings.HeadsmanAt : Settings.ButcherAt) - _knowledge.KnownKills));
            _reputation.Announce();
        }

        private void Rumour()
        {
            Hero victim = Victim();
            if (victim == null) { Nobody(); return; }
            if (Behead(victim)) _knowledge.LeakNow(victim.StringId);
        }

        // ---- Casting

        private static bool Free(Hero h)
        {
            return h != null && h.IsAlive && h.IsActive && h.IsLord && !h.IsChild && !h.IsPrisoner && h.Clan != null && h.Clan != Clan.PlayerClan
                   && h.PartyBelongedTo?.MapEvent == null && h.PartyBelongedTo?.SiegeEvent == null && h.PartyBelongedTo?.Army == null
                   && h.CurrentSettlement?.SiegeEvent == null;
        }

        private static bool Peaceful(Hero h) { return h.MapFaction != null && !h.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction) && h.MapFaction != Hero.MainHero.MapFaction; }

        /// <summary>Ordinary lords of a kingdom whose clan head is free to talk. Never clan heads, so no clan or realm falls apart.</summary>
        private static IEnumerable<Hero> Victims()
        {
            return Kingdom.All.Where(k => !k.IsEliminated).SelectMany(k => k.AliveLords)
                .Where(h => Free(h) && Peaceful(h) && !h.IsClanLeader && !h.Clan.HasBloodFeudWithPlayer && Free(h.Clan.Leader)).ToList();
        }

        private static Hero Victim() { return Victims().FirstOrDefault(); }

        private static IEnumerable<Hero> Leaders()
        {
            return Kingdom.All.Where(k => !k.IsEliminated).SelectMany(k => k.Clans).Select(c => c.Leader).Where(h => Free(h) && Peaceful(h)).ToList();
        }

        /// <summary>A real execution by the player, but with nobody watching wherever the player happens to stand.</summary>
        private bool Behead(Hero victim)
        {
            Witnesses.Ignore = true;
            try { KillCharacterAction.ApplyByExecution(victim, Hero.MainHero, false, true); }
            finally { Witnesses.Ignore = false; }
            if (_heads.IsCarrying(victim.StringId)) return true;
            Log.Info("[Heads Will Roll] Scenario stopped: no head was added for " + victim.Name + ".");
            return false;
        }

        private static void Talk(Hero hero)
        {
            hero.SetHasMet();
            CampaignMapConversation.OpenConversation(new ConversationCharacterData(CharacterObject.PlayerCharacter, PartyBase.MainParty),
                new ConversationCharacterData(hero.CharacterObject, hero.PartyBelongedTo?.Party, noHorse: true, noBodyguards: true));
        }

        private static void Nobody()
        {
            Log.Info("[Heads Will Roll] Nobody suitable is free right now. Wait a day, or try a campaign where you are at peace with more kingdoms.");
        }
    }
}
