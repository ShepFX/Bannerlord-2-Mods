using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>Small helpers shared by street jobs, road events and dialogue.</summary>
    internal static class StreetTools
    {
        public static int Between(int low, int high) { return low + MBRandom.RandomInt(Math.Max(1, high - low + 1)); }

        public static T AnyOf<T>(IList<T> list) where T : class { return list == null || list.Count == 0 ? null : list[MBRandom.RandomInt(list.Count)]; }

        /// <summary>A whole number of things, at least one.</summary>
        public static int Some(float amount) { return Math.Max(1, (int)Math.Round(amount)); }

        public static ItemObject Item(string id) { return Game.Current?.ObjectManager.GetObject<ItemObject>(id); }

        /// <summary>Puts goods in the baggage. Returns how to describe them, or nothing if the game has no such item.</summary>
        public static string GiveItem(string id, int count)
        {
            ItemObject item = Item(id);
            if (item == null || count <= 0 || MobileParty.MainParty == null) return "";
            MobileParty.MainParty.ItemRoster.AddToCounts(item, count);
            return count + " x " + item.Name;
        }

        public static void Morale(float change) { if (MobileParty.MainParty != null) MobileParty.MainParty.RecentEventsMorale += change; }

        /// <summary>Ordinary soldiers leave the party for good. Returns how many.</summary>
        public static int LoseTroops(int count)
        {
            int lost = 0;
            for (int i = 0; i < count; i++)
            {
                var regulars = MobileParty.MainParty.MemberRoster.GetTroopRoster().Where(e => e.Character != null && !e.Character.IsHero && e.Number > 0).ToList();
                if (regulars.Count == 0) break;
                CharacterObject unlucky = regulars.OrderBy(e => e.Character.Level).ThenByDescending(e => e.Number).First().Character;
                MobileParty.MainParty.MemberRoster.AddToCounts(unlucky, -1);
                lost++;
            }
            return lost;
        }

        /// <summary>Takes in recruits, as far as the party has room. Returns how many joined.</summary>
        public static int GainTroops(CharacterObject troop, int count)
        {
            if (troop == null) return 0;
            int room = Math.Max(0, PartyBase.MainParty.PartySizeLimit - PartyBase.MainParty.NumberOfAllMembers);
            int joining = Math.Min(room, count);
            if (joining > 0) MobileParty.MainParty.MemberRoster.AddToCounts(troop, joining);
            return joining;
        }

        public static Settlement Nearest(Func<Settlement, bool> fits)
        {
            return Settlement.All.Where(s => s != null && fits(s)).OrderBy(s => s.GetPosition2D.DistanceSquared(MobileParty.MainParty.GetPosition2D)).FirstOrDefault();
        }

        /// <summary>A lord worth knowing something about. People the player has met come first, since only they can be found again easily.</summary>
        public static Hero SomeoneWithASecret(Settlement near = null, Hero except = null)
        {
            List<Hero> lords = Hero.AllAliveHeroes.Where(h => h.IsLord && !h.IsChild && h.Clan != null && h.Clan != Clan.PlayerClan && !h.Clan.IsBanditFaction
                                                              && !h.Clan.IsEliminated && h != except && !Ledger.Current.KnowsSecretOf(h)).ToList();
            List<Hero> met = lords.Where(h => h.HasMet).ToList();
            List<Hero> local = near == null ? new List<Hero>() : lords.Where(h => h.MapFaction == near.MapFaction && (h.IsClanLeader || h.Clan == near.OwnerClan)).ToList();
            return AnyOf(met.Where(local.Contains).ToList()) ?? AnyOf(met) ?? AnyOf(local) ?? AnyOf(lords);
        }

        public static Hero CompanionHere()
        {
            return Clan.PlayerClan.Companions.FirstOrDefault(h => h.IsAlive && h.PartyBelongedTo == MobileParty.MainParty && !h.IsWounded);
        }

        /// <summary>Opens a conversation from anywhere, for test scenarios.</summary>
        public static void Talk(Hero hero)
        {
            if (hero == null) { Ui.Log("[Shep's Roguery] Nobody suitable is free right now."); return; }
            hero.SetHasMet();
            CampaignMapConversation.OpenConversation(new ConversationCharacterData(CharacterObject.PlayerCharacter, PartyBase.MainParty),
                new ConversationCharacterData(hero.CharacterObject, hero.PartyBelongedTo?.Party, noHorse: true, noBodyguards: true));
        }

        /// <summary>A clan leader who is at peace with the player and free to talk.</summary>
        public static Hero FreeLeader()
        {
            return Clan.All.Where(c => !c.IsEliminated && !c.IsBanditFaction && c != Clan.PlayerClan && c.Kingdom != null).Select(c => c.Leader)
                .Where(h => h != null && h.IsAlive && h.IsActive && !h.IsPrisoner && !h.IsChild && h.MapFaction != null && !h.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)
                            && h.PartyBelongedTo?.MapEvent == null && h.CurrentSettlement?.SiegeEvent == null)
                .OrderByDescending(h => h.HasMet).ThenByDescending(h => h.Gold).FirstOrDefault();
        }
    }
}
