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
        public static int WitnessDisapproval(int relationWithVictim, int mercy, int honor, int baseDisapproval)
        {
            if (relationWithVictim <= EnemyAt) return 0;   // glad to see it
            if (mercy < 0) return 0;                       // cruel lords shrug
            return -Math.Max(0, Math.Min(25, baseDisapproval + 5 * Math.Max(0, mercy + honor)));
        }

        /// <param name="rank">What the victim was: 0 lord, 1 clan leader, 2 ruler.</param>
        public static Reaction Judge(bool sameClan, bool relative, int relation, bool sameFaction, bool atWar, bool isRuler,
            int mercy, int honor, int rank, out int change)
        {
            int decency = Math.Max(0, mercy + honor);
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
            if (mercy + honor > 0) { change = -5 * decency; return Reaction.Disgust; }
            if (mercy + honor < 0) { change = 4; return Reaction.Impressed; }
            change = 0;
            return Reaction.Indifferent;
        }

        /// <summary>Chance in percent that a lord believes someone else did the killing.</summary>
        public static int FrameChance(int roguery, int charm, int listenerLikesPlayer, int listenerLikesCulprit,
            int culpritLikesVictim, bool culpritAtWarWithVictim, bool listenerFeudsWithPlayer)
        {
            int chance = 40 + roguery / 6 + charm / 12 + listenerLikesPlayer / 4;
            if (listenerLikesCulprit >= FriendAt) chance -= 20;
            if (listenerLikesCulprit <= EnemyAt) chance += 10;
            if (culpritLikesVictim >= FriendAt) chance -= 25;
            if (culpritLikesVictim <= EnemyAt) chance += 15;
            if (culpritAtWarWithVictim) chance += 15;
            if (listenerFeudsWithPlayer) chance -= 40;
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

        public static int BountyReward(int rank, float multiplier)
        {
            return (int)((rank == 2 ? 200000 : rank == 1 ? 100000 : 50000) * multiplier);
        }
    }
}
