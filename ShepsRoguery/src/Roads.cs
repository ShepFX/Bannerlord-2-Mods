using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>Distances, and names for people who only ever exist in a story.</summary>
    public static class Roads
    {
        /// <summary>How far apart two places are in "town to town" steps: 1 is the next town over. 99 if there is no road.</summary>
        public static float Steps(Settlement a, Settlement b)
        {
            if (a == null || b == null) return 99f;
            if (a == b) return 0f;
            try
            {
                float d = Campaign.Current.Models.MapDistanceModel.GetDistance(a, b, false, false, MobileParty.NavigationType.Default);
                float unit = Campaign.Current.GetAverageDistanceBetweenClosestTwoTownsWithNavigationType(MobileParty.NavigationType.Default);
                if (float.IsNaN(d) || d < 0f || d > 100000f || unit < 1f) return 99f;
                return d / unit;
            }
            catch (Exception) { return 99f; }                     // no route in the game's table
        }

        /// <summary>Days a party needs for a distance, with time to spare.</summary>
        public static int Days(float steps) { return Math.Max(4, 4 + (int)Math.Ceiling(steps * 2f)); }

        public static bool AtWarWithPlayer(Settlement s)
        {
            return s?.MapFaction != null && Hero.MainHero.MapFaction != null && s.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction);
        }

        /// <summary>Somewhere the player could be sent to break the law.</summary>
        public static bool GoodTarget(Settlement s)
        {
            return s != null && s.OwnerClan != null && s.OwnerClan != Clan.PlayerClan && !s.IsUnderSiege && !s.IsUnderRaid && s.MapFaction != null;
        }

        /// <summary>A few places near another, nearest first but a little shuffled.</summary>
        public static List<Settlement> Near(Settlement from, IEnumerable<Settlement> places, float maxSteps)
        {
            return places.Where(p => p != from && GoodTarget(p)).Select(p => new KeyValuePair<Settlement, float>(p, Steps(from, p)))
                .Where(p => p.Value <= maxSteps).OrderBy(p => p.Value + MBRandom.RandomFloat * 1.5f).Select(p => p.Key).ToList();
        }

        /// <summary>A first name that suits the place.</summary>
        public static string NameFrom(Settlement s)
        {
            var names = MBRandom.RandomFloat < 0.6f ? s?.Culture?.MaleNameList : s?.Culture?.FemaleNameList;
            return names == null || names.Count == 0 ? "Old Marek" : Clean(names[MBRandom.RandomInt(names.Count)].ToString());
        }

        /// <summary>Text that is safe in the save.</summary>
        public static string Clean(string text) { return (text ?? "").Replace("|", " ").Replace("{", "(").Replace("}", ")"); }
    }
}
