using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.ObjectSystem;

namespace HeadsWillRoll
{
    /// <summary>
    /// Wars promised in conversation. They start once the player is back on the open map, so nobody is stranded
    /// mid-scene in a hostile hall. An entry is "attacker" (against the player's side) or "attacker>defender".
    /// </summary>
    public class PendingWars
    {
        public List<string> Entries = new List<string>();

        public void AgainstPlayer(IFaction attacker) { Add(attacker.StringId); }
        public void Between(IFaction attacker, IFaction defender) { Add(attacker.StringId + ">" + defender.StringId); }
        private void Add(string entry) { if (!Entries.Contains(entry)) Entries.Add(entry); }

        public static bool Possible(IFaction attacker, IFaction defender)
        {
            return Settings.AllowWar && attacker != null && defender != null && attacker != defender && !attacker.IsEliminated && !defender.IsEliminated
                   && !attacker.IsBanditFaction && !defender.IsBanditFaction && !attacker.IsAtWarWith(defender);
        }

        public void Tick()
        {
            if (Entries.Count == 0 || PlayerEncounter.Current != null || Settlement.CurrentSettlement != null
                || MobileParty.MainParty.MapEvent != null || Campaign.Current.ConversationManager.IsConversationInProgress) return;
            List<string> wars = Entries;
            Entries = new List<string>();
            foreach (string entry in wars)
            {
                string[] sides = entry.Split('>');
                IFaction attacker = FindFaction(sides[0]);
                IFaction defender = sides.Length > 1 ? FindFaction(sides[1]) : Hero.MainHero.MapFaction;
                if (Possible(attacker, defender)) DeclareWarAction.ApplyByDefault(attacker, defender);
            }
        }

        public static IFaction FindFaction(string id) { return (IFaction)Find<Kingdom>(id) ?? Find<Clan>(id); }

        public static T Find<T>(string id) where T : MBObjectBase
        {
            return string.IsNullOrEmpty(id) ? null : Campaign.Current.CampaignObjectManager.Find<T>(id);
        }
    }
}
