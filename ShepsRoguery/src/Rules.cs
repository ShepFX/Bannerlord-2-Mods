using System;

namespace ShepsRoguery
{
    public enum Gear { Lockpicks, Poison, Papers, Rope }

    /// <summary>The balance rules, kept free of game objects so they are easy to read, tweak and test.</summary>
    public static class Rules
    {
        public static readonly string[] Ranks = { "Nobody", "Pickpocket", "Cutpurse", "Burglar", "Shadow", "Master Thief", "Prince of Thieves" };
        private static readonly int[] RankAt = { 0, 10, 40, 100, 220, 450, 900 };

        public static int RankOf(int standing)
        {
            int rank = 0;
            for (int i = 0; i < RankAt.Length; i++) if (standing >= RankAt[i]) rank = i;
            return rank;
        }

        /// <summary>Standing needed for the next rank, or 0 at the top.</summary>
        public static int NextRankAt(int standing)
        {
            int next = RankOf(standing) + 1;
            return next < RankAt.Length ? RankAt[next] : 0;
        }

        /// <summary>Chance in percent for a job. Difficulty: 0 is trivial, 30 a normal burglary, 60 the hardest there is.</summary>
        /// <param name="heat">0 to 100: how alert the place is.</param>
        /// <param name="helps">Anything else in the player's favour, in percent.</param>
        public static int Chance(int difficulty, int roguery, float heat, bool cased, int rank, int helps = 0)
        {
            float chance = 75 - difficulty + roguery * 0.2f - heat * 0.4f + (cased ? 15 : 0) + rank * 2 + helps;
            return Math.Max(5, Math.Min(95, (int)Math.Round(chance)));
        }

        /// <summary>How much of its value a fence pays, 0 to 1.</summary>
        public static float FencePays(int roguery, int trade, int rank)
        {
            return Math.Min(0.9f, 0.35f + roguery * 0.0008f + trade * 0.0004f + rank * 0.03f);
        }

        public static int Price(Gear gear)
        {
            switch (gear)
            {
                case Gear.Lockpicks: return 150;
                case Gear.Poison: return 1200;
                case Gear.Papers: return 800;
                default: return 250;
            }
        }

        public static string NameOf(Gear gear)
        {
            switch (gear)
            {
                case Gear.Lockpicks: return "Lockpicks";
                case Gear.Poison: return "Poison";
                case Gear.Papers: return "Forged papers";
                default: return "Rope and hook";
            }
        }

        public static int BribePrice(float heat, int clanTier, float severity)
        {
            return (int)((300 + heat * 25 + clanTier * 400) * Math.Max(0.5f, severity));
        }

        public static string HeatWord(float heat)
        {
            return heat < 5 ? "asleep" : heat < 25 ? "calm" : heat < 50 ? "watchful" : heat < 75 ? "on edge" : "hunting for you";
        }
    }
}
