using System;

namespace HeadsWillRoll
{
    public enum Reaction { Kin, Grief, Betrayed, Joy, Impressed, Indifferent, Disgust }

    /// <summary>The balance rules, kept free of game objects so they are easy to read, tweak and test.</summary>
    public static class Verdict
    {
        public const int FriendAt = 20;
        public const int EnemyAt = -10;

        /// <summary>Relation change with a lord who watches the execution but is not family.</summary>
        public static int WitnessDisapproval(int relationWithVictim, int mercy, int honor, int baseDisapproval, int leniency = 0)
        {
            if (relationWithVictim <= EnemyAt) return 0;   // glad to see it
            if (mercy < 0) return 0;                       // cruel lords shrug
            return -Math.Max(0, Math.Min(25, baseDisapproval + 5 * (Math.Max(0, mercy + honor) - leniency)));
        }

        /// <param name="rank">What the victim was: 0 lord, 1 clan leader, 2 ruler.</param>
        public static Reaction Judge(bool sameClan, bool relative, int relation, bool sameFaction, bool atWar, bool isRuler,
            int mercy, int honor, int rank, out int change, int leniency = 0)
        {
            int temper = mercy + honor - leniency;           // the person, and the customs they grew up with
            int decency = Math.Max(0, temper);
            if (sameClan) { change = -100; return Reaction.Kin; }
            if (relative) { change = -60; return Reaction.Grief; }
            if (relation >= FriendAt)
            {
                change = Math.Max(-50, -(15 + relation / 4 + 5 * decency));
                return Reaction.Grief;
            }
            if (relation <= EnemyAt || (atWar && !sameFaction))
            {
                int joy = 8 + Math.Max(0, -relation) / 5 + 6 * rank - 4 * decency;
                if (joy > 0) { change = Math.Min(40, joy); return Reaction.Joy; }
                change = -5;                               // an honourable enemy takes no pleasure in it
                return Reaction.Disgust;
            }
            if (sameFaction) { change = isRuler ? -40 : -20; return Reaction.Betrayed; }
            if (temper > 0) { change = -5 * decency; return Reaction.Disgust; }
            if (temper < 0) { change = 4; return Reaction.Impressed; }
            change = 0;
            return Reaction.Indifferent;
        }

        /// <summary>Chance in percent that a lord believes someone else did the killing.</summary>
        public static int FrameChance(int roguery, int charm, int listenerLikesPlayer, int listenerLikesCulprit,
            int culpritLikesVictim, bool culpritAtWarWithVictim, bool listenerFeudsWithPlayer, bool secretKnown = false)
        {
            int chance = 40 + roguery / 6 + charm / 12 + listenerLikesPlayer / 4;
            if (listenerLikesCulprit >= FriendAt) chance -= 20;
            if (listenerLikesCulprit <= EnemyAt) chance += 10;
            if (culpritLikesVictim >= FriendAt) chance -= 25;
            if (culpritLikesVictim <= EnemyAt) chance += 15;
            if (culpritAtWarWithVictim) chance += 15;
            if (listenerFeudsWithPlayer) chance -= 40;
            if (secretKnown) chance += 20;
            return Math.Max(5, Math.Min(90, chance));
        }

        /// <summary>Chance in percent that returning a head persuades the head of the family to end the feud.</summary>
        public static int PeaceChance(int charm, int mercy, int honor)
        {
            return Math.Max(5, Math.Min(90, 35 + 12 * (mercy + honor) + charm / 6));
        }

        /// <summary>Chance in percent that the family works out who did it when the player brings a body "found" on the road.</summary>
        public static int SuspicionChance(int charm)
        {
            return Math.Max(10, 35 - charm / 10);
        }

        /// <summary>A number that is always the same for the same person.</summary>
        public static int Seed(string id)
        {
            uint hash = 2166136261;
            foreach (char c in id ?? "") hash = (hash ^ c) * 16777619;
            return (int)(hash >> 1);
        }

        /// <summary>How a captive faces the axe: the brave curse, the timid beg, the rich pay and schemers trade what they know.</summary>
        public static Words LastWords(int valor, int honor, int calculating, bool canPay, int seed)
        {
            int curse = 2 * valor + honor + seed % 4;
            int beg = -2 * valor + (seed >> 4) % 4;
            int ransom = canPay ? 1 - honor + (seed >> 8) % 4 : -99;
            int secret = 2 * calculating - 2 * honor + (seed >> 12) % 4;
            int best = Math.Max(Math.Max(curse, beg), Math.Max(ransom, secret));
            return best == ransom ? Words.Ransom : best == secret ? Words.Secret : best == curse ? Words.Curse : Words.Beg;
        }

        /// <summary>How a crowd takes a public execution.</summary>
        /// <param name="nature">The victim's mercy and honour added together.</param>
        public static void Crowd(int nature, bool enemy, bool countryman, int rank, int leniency, out int security, out int loyalty)
        {
            security = 6 + 3 * rank;
            int mood = -3 * nature + (enemy ? 3 : -3) + (countryman ? -4 : 0) + 2 * leniency;
            loyalty = Math.Max(-15, Math.Min(15, mood * (2 + rank) / 2));
        }

        public static int Notoriety(int knownKills, int headsmanAt, int butcherAt)
        {
            if (butcherAt > 0 && knownKills >= butcherAt) return 2;
            return headsmanAt > 0 && knownKills >= headsmanAt ? 1 : 0;
        }

        public static bool RefusesDeals(int notoriety, int honor, int relation)
        {
            return relation < FriendAt && ((notoriety == 1 && honor >= 1) || (notoriety >= 2 && honor >= 0 && (honor > 0 || relation < 0)));
        }

        /// <param name="odds">The player's strength divided by theirs.</param>
        public static bool Yields(int notoriety, float odds, int valor, int honor)
        {
            if (notoriety <= 0 || valor > notoriety - 1) return false;
            float needed = (notoriety >= 2 ? 3f : 5f) + Math.Max(0, honor) + Math.Min(0, valor) * 0.5f;
            return odds >= needed;
        }

        public static int BountyReward(int rank, float multiplier)
        {
            return (int)((rank == 2 ? 200000 : rank == 1 ? 100000 : 50000) * multiplier);
        }
    }
}
