using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.MapEvents;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Library;

namespace HeadsWillRoll
{
    /// <summary>Works out which lords are standing close enough to see the player behead someone.</summary>
    public static class Witnesses
    {
        /// <summary>Set while a test scenario stages a secret execution.</summary>
        public static bool Ignore;

        public static List<Hero> Find(Hero victim)
        {
            var seen = new HashSet<Hero>();
            MobileParty main = MobileParty.MainParty;
            if (main == null || Ignore) return new List<Hero>();

            // Lords marching in the same army, once they have actually joined up.
            Army army = main.Army;
            if (army?.LeaderParty != null && (army.LeaderParty == main || main.AttachedTo == army.LeaderParty))
            {
                AddParty(seen, army.LeaderParty.Party);
                foreach (MobileParty p in army.LeaderParty.AttachedParties) AddParty(seen, p.Party);
            }

            // Lords who fought beside the player in the battle that is just ending.
            if (main.MapEvent != null)
            {
                foreach (MapEventParty p in main.MapEvent.PartiesOnSide(PartyBase.MainParty.Side)) AddParty(seen, p.Party);
            }

            Settlement settlement = Settlement.CurrentSettlement;
            if (Settings.SettlementLordsWitness && settlement != null)
            {
                foreach (Hero h in settlement.HeroesWithoutParty) seen.Add(h);
                foreach (MobileParty p in settlement.Parties) AddParty(seen, p.Party);
            }

            if (Settings.PrisonersWitness) AddRoster(seen, main.PrisonRoster);

            return seen.Where(h => h != null && h != victim && h != Hero.MainHero && h.IsAlive && h.IsLord && !h.IsChild
                                   && h.Clan != null && h.Clan != Clan.PlayerClan
                                   && (Settings.PrisonersWitness || !h.IsPrisoner)).ToList();
        }

        /// <summary>One entry per clan, holding its angriest witness. Relations are kept clan to clan.</summary>
        public static List<KeyValuePair<Hero, int>> Penalties(Hero victim)
        {
            var result = new List<KeyValuePair<Hero, int>>();
            // The game already treats executions during a blood feud as fair play.
            if (victim.Clan == null || victim.Clan.HasBloodFeudWithPlayer) return result;
            foreach (IGrouping<Clan, Hero> clan in Find(victim).GroupBy(h => h.Clan))
            {
                result.Add(clan.Select(h => new KeyValuePair<Hero, int>(h, PenaltyFor(h, victim))).OrderBy(p => p.Value).First());
            }
            return result.OrderBy(p => p.Value).ToList();
        }

        private static int PenaltyFor(Hero witness, Hero victim)
        {
            if (witness.Clan == victim.Clan) return -100;
            int relation = witness.Clan.GetRelationWithClan(victim.Clan);
            int personal = Verdict.WitnessDisapproval(relation, witness.GetTraitLevel(DefaultTraits.Mercy),
                witness.GetTraitLevel(DefaultTraits.Honor), Settings.WitnessBaseDisapproval, Cultures.Leniency(witness));
            if (relation <= Verdict.EnemyAt) return personal;
            // Friends and countrymen of the victim react as strongly as the game says they should. Two clans without
            // a kingdom are not countrymen, although the game's own check would treat them that way.
            bool friend = relation >= Campaign.Current.Models.DiplomacyModel.MaxNeutralRelationLimit;
            if (!friend && witness.Clan.Kingdom == null) return personal;
            int vanilla = ExecutionCampaignBehavior.GetBloodFeudStartRelationPenaltyToOtherClan(victim, witness.Clan);
            return Math.Min(vanilla, personal);
        }

        private static void AddParty(HashSet<Hero> set, PartyBase party)
        {
            if (party != null) AddRoster(set, party.MemberRoster);
        }

        private static void AddRoster(HashSet<Hero> set, TroopRoster roster)
        {
            foreach (TroopRosterElement e in roster.GetTroopRoster())
            {
                if (e.Character != null && e.Character.IsHero) set.Add(e.Character.HeroObject);
            }
        }
    }
}
