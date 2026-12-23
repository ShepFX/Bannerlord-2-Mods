using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>When a place wants the player badly enough, it pays somebody to go and fetch them.</summary>
    public class BountyHuntersBehavior : CampaignBehaviorBase, IHasScenarios
    {
        private const float HeatNeeded = 50f;

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () => Ui.Try("sending bounty hunters", Daily));
        }

        public override void SyncData(IDataStore store) { }

        private static bool OnTheRoad
        {
            get
            {
                MobileParty main = MobileParty.MainParty;
                return main != null && Settlement.CurrentSettlement == null && !Hero.MainHero.IsPrisoner && main.MapEvent == null && main.Army == null && main.BesiegedSettlement == null && !main.IsCurrentlyAtSea
                       && Campaign.Current.CurrentMenuContext == null && !Campaign.Current.ConversationManager.IsConversationInProgress;
            }
        }

        private static void Daily()
        {
            if (!Settings.BountyHunters || Ledger.Current.Holds("hunters") || !OnTheRoad) return;
            Settlement angry = Ledger.Current.HotPlaces.OrderByDescending(s => Ledger.Current.Heat(s)).FirstOrDefault();
            if (angry == null || Ledger.Current.Heat(angry) < HeatNeeded || MBRandom.RandomFloat > Ledger.Current.Heat(angry) / 700f) return;
            Arrive(angry);
        }

        private static void Arrive(Settlement angry)
        {
            Ledger l = Ledger.Current;
            l.Hold("hunters", 12);
            int hunters = 8 + (int)(l.Heat(angry) / 6f) + l.Rank * 2;
            int price = 800 + (int)(l.Heat(angry) * 30f) + Clan.PlayerClan.Tier * 400;
            int healthy = MobileParty.MainParty.MemberRoster.TotalHealthyCount;
            int battle = Clamp(30 + (healthy - hunters) * 2);
            int duel = Clamp(20 + Math.Max(Hero.MainHero.GetSkillValue(DefaultSkills.OneHanded), Math.Max(Hero.MainHero.GetSkillValue(DefaultSkills.TwoHanded), Hero.MainHero.GetSkillValue(DefaultSkills.Polearm))) / 3);
            int bluff = Clamp(15 + Hero.MainHero.GetSkillValue(DefaultSkills.Charm) / 4 + Ledger.Roguery / 8);
            int slip = Clamp(25 + Ledger.Roguery / 5 + Hero.MainHero.GetSkillValue(DefaultSkills.Scouting) / 6 - healthy / 10);
            string leader = Ui.One("a woman with a ledger under one arm and a crossbow under the other", "a very polite man with no ears", "two brothers who finish each other's threats", "a priest who gave it up because the pay was poor");
            Ui.Ask("Bounty hunters", hunters + " bounty hunters block the road. " + angry.Name + " has paid them to bring you in. If they win, they take 40% of your gold and all your stolen goods.\n\nTheir leader is " + leader + ".", new[]
            {
                new Choice("Pay more than " + angry.Name + " does (" + Ui.Gold(price) + ")", "Always works.", () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, price);
                    Gone(angry, 10f, "You paid " + Ui.Gold(price) + " and they ride away. The leader even writes you a receipt.");
                }, Hero.MainHero.Gold >= price),
                new Choice("Fight them with your men (" + battle + "%)", "Your healthy troops against " + hunters + " of theirs. Some of yours will be wounded.", () =>
                {
                    bool won = Ledger.Roll(battle);
                    Wound(won ? hunters / 4 : hunters / 2);
                    if (won) { l.AddStanding(6); Gone(angry, 20f, "You won the fight. Some of your men may be wounded. Standing: +6."); }
                    else Robbed();
                }, healthy > 1),
                new Choice("Challenge their leader (" + duel + "%)", "Your weapon skill. Hurts either way.", () =>
                {
                    Hero.MainHero.HitPoints = Math.Max(1, Hero.MainHero.HitPoints - 20);
                    if (Ledger.Roll(duel)) { l.AddStanding(8); Gone(angry, 20f, "You killed their leader and the rest rode off. You lost 20 health. Standing: +8."); }
                    else Robbed();
                }),
                new Choice("\"You have the wrong person.\" (" + bluff + "%)", "Charm and Roguery.", () =>
                {
                    if (Ledger.Roll(bluff)) { Ledger.Learn(150f); Gone(angry, 5f, Ui.One("They believed you, said sorry and rode off after somebody else.", "They believed you, and you sent them down the wrong road. One of them gave you an apple.")); }
                    else Robbed();
                }),
                l.Has(Gear.Papers) > 0 ? new Choice("Show forged papers (85%)", "Uses up one set.", () =>
                {
                    l.Use(Gear.Papers);
                    if (Ledger.Roll(85)) Gone(angry, 15f, "They believed your forged papers, which say you are a magistrate. You fined them for blocking the road. One set of papers is gone.");
                    else Robbed();
                }) : null,
                l.Has(Gear.Poison) > 0 ? new Choice("Offer them wine first", "Uses up one dose of poison. They are thirsty people.", () =>
                {
                    l.Use(Gear.Poison);
                    TraitXp(-50);
                    l.AddStanding(5);
                    Gone(angry, 15f, "They drank the poisoned wine and nobody is left to follow you. Standing: +5. One dose of poison is gone.");
                }) : null,
                new Choice("Vanish into the trees (" + slip + "%)", "Roguery and Scouting. Harder with a large party.", () =>
                {
                    if (Ledger.Roll(slip)) { Ledger.Learn(150f); Gone(angry, 0f, "You slipped away into the trees and they lost your trail."); }
                    else Robbed();
                })
            }, false);
        }

        private static int Clamp(int chance) { return Math.Max(5, Math.Min(90, chance + Settings.OddsBonus)); }

        private static void TraitXp(int xp) { TaleWorlds.CampaignSystem.CharacterDevelopment.TraitLevelingHelper.OnIncidentResolved(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Honor, xp); }

        private static void Wound(int men)
        {
            men = Math.Min(men, MobileParty.MainParty.MemberRoster.TotalRegulars - MobileParty.MainParty.MemberRoster.TotalWoundedRegulars);
            if (men > 0) MobileParty.MainParty.MemberRoster.WoundNumberOfNonHeroTroopsRandomly(men);
        }

        private static void Gone(Settlement angry, float cooled, string how)
        {
            Ledger.Current.Count("hunters");
            Ledger.Current.AddHeat(angry, -cooled);
            Ui.Panel("The bounty hunters are gone", how, cooled > 0f ? "The hunt for you in " + angry.Name + " has cooled too." : "");
        }

        /// <summary>They take everything worth carrying. Dragging the player across the map to a dungeon is left to the lords.</summary>
        private static void Robbed()
        {
            Ledger l = Ledger.Current;
            int gold = Math.Min(20000, Math.Max(0, Hero.MainHero.Gold) * 2 / 5), loot = l.Loot;
            if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, gold, true);
            l.AddLoot(-loot);
            l.AddStanding(-4);
            Hero.MainHero.HitPoints = Math.Max(1, Hero.MainHero.HitPoints - 40);
            MobileParty.MainParty.RecentEventsMorale -= 10f;
            Ui.Panel("Robbed by the bounty hunters", "You lost " + Ui.Gold(gold) + (loot > 0 ? " and all your stolen goods, worth " + Ui.Gold(loot) : "") + ", 40 health and some of your men's respect. Standing: -4.",
                "You were carrying more than the bounty was worth, so they robbed you and left you by the road.");
        }

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("Bounty hunters now", "They find you wherever you are, sent by the town nearest to here.", () =>
            {
                Settlement town = ContractsBehavior.NearestTown();
                if (town == null) return;
                if (Ledger.Current.Heat(town) < 60f) Ledger.Current.AddHeat(town, 60f);
                Arrive(town);
            });
        }
    }
}
