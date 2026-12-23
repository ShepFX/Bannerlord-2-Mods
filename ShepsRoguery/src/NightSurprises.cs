using System.Collections.Generic;
using System.Linq;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>What is different about tonight.</summary>
    public enum Surprise { None, ShortShift, DoubleWatch, Restless, Lookalike, Bodyguard, Inspection, Hurry, Noises, TwoStops }

    /// <summary>Somebody else who is about, and what the player can get out of them.</summary>
    public class Stranger
    {
        public string Name, Action, Hint, Result, Code;

        /// <summary>The codes are carried in the job and paid out once the player is safely away.</summary>
        public static List<Stranger> All()
        {
            int purse = 100 + MBRandom.RandomInt(400), cup = 400 + MBRandom.RandomInt(1100);
            return new List<Stranger>
            {
                new Stranger { Code = "gold:" + purse, Name = "Drunk merchant", Action = "Cut his purse", Hint = "A drunk merchant has lost his way home. His purse looks heavy.", Result = "The purse comes away in your hand. He thanks you for holding him up." },
                new Stranger { Code = "loot:" + cup, Name = "Tired servant", Action = "Lift the silver cup from his tray", Hint = "A servant is about with the good silver.", Result = "The cup is under your coat. He will count them again in the morning." },
                new Stranger { Code = "papers", Name = "Clerk", Action = "Take a sealed blank from his folder", Hint = "A clerk is up late, with a folder full of sealed papers.", Result = "A warrant, signed and sealed, with no name on it yet." },
                new Stranger { Code = "gossip", Name = "Talkative groom", Action = "Ask him about the watch", Hint = "A groom is about who tells everybody everything.", Result = "He tells you when the guard changes, for the next two weeks. He never asks who you are." },
                new Stranger { Code = "friend", Name = "Pickpocket in trouble", Action = "Show him the way out", Hint = "Another thief is hiding here, badly.", Result = "He is gone before you have finished whispering. The right people will hear about this." }
            };
        }
    }

    public static class NightSurprises
    {
        public static Surprise? Forced;                             // set by the test menu
        private static readonly List<Surprise> _recent = new List<Surprise>();
        private static int _lastTalk = -1;

        public static bool Fits(Surprise t, NightJob j)
        {
            bool keys = j.Kind == JobKind.Strongroom || j.Kind == JobKind.Plant || j.Kind == JobKind.Sabotage;
            switch (t)
            {
                case Surprise.Lookalike: return keys;
                case Surprise.TwoStops: return j.Kind == JobKind.Strongroom || j.Kind == JobKind.Sabotage;
                case Surprise.Restless: return j.Kind != JobKind.Eavesdrop;
                case Surprise.Bodyguard: return j.Kind == JobKind.Assassinate || j.Kind == JobKind.Strongroom;
                default: return true;
            }
        }

        public static Surprise Pick(NightJob j)
        {
            if (Forced != null)
            {
                Surprise wanted = Forced.Value;
                Forced = null;
                if (Fits(wanted, j)) return wanted;
            }
            List<Surprise> open = System.Enum.GetValues(typeof(Surprise)).Cast<Surprise>().Where(t => Fits(t, j) && !_recent.Contains(t)).ToList();
            Surprise twist = open[MBRandom.RandomInt(open.Count)];
            _recent.Add(twist);
            if (_recent.Count > 4) _recent.RemoveAt(0);
            return twist;
        }

        /// <summary>Told as the player goes in. Nothing, if the surprise is one that comes later.</summary>
        public static string Line(Surprise t, NightJob j)
        {
            switch (t)
            {
                case Surprise.ShortShift: return "There is a feast tonight. Fewer guards are on duty.";
                case Surprise.DoubleWatch: return "Somebody is nervous. There are more guards than usual.";
                case Surprise.Restless: return j.Kind == JobKind.Assassinate ? j.Target.Name + " cannot sleep, and keeps walking about." : "The " + j.TargetName.ToLower() + " will not sit still tonight.";
                case Surprise.Lookalike: return "Two men fit the description. Only one of them is yours.";
                case Surprise.Bodyguard: return "Your mark has a guard of his own tonight.";
                case Surprise.Hurry: return "Be quick. Your mark will not be here for long.";
                case Surprise.Noises: return "The place is full of cats. Every crash will draw the guards.";
                default: return "";
            }
        }

        private static readonly string[][] Talk =
        {
            new[] { "...and he must never find out who paid for it...", "...lower your voice, these walls have ears...", "...then I saw the letter myself, with the seal on it..." },
            new[] { "...half the garrison has not been paid since spring...", "...he says the money is coming. It is always coming...", "...so if somebody opened a gate one night, who would stop him?..." },
            new[] { "...she did not fall. People do not fall off a balcony twice...", "...the doctor was paid to say it was a fever...", "...and her brother still asks about it at every feast..." },
            new[] { "...three wagons go in full, and three come out empty, but nothing is in the store...", "...the steward signs for it himself...", "...then the steward owns a very good house for a steward..." },
            new[] { "...he swore loyalty to both of them in the same week...", "...one of them is going to notice...", "...only if somebody shows them the two letters side by side..." },
            new[] { "...the boy looks nothing like him. Everybody has seen it...", "...everybody except him...", "...heaven help us on the day he buys a mirror..." },
            new[] { "...the wall by the old mill was repaired with sand...", "...sand? Who approved that?...", "...the same man who sold them the sand..." },
            new[] { "...change the password. A child told it to me this morning...", "...it was the captain's own child...", "...then change the captain..." }
        };

        /// <summary>What the two men are saying tonight.</summary>
        public static string[] Whispers()
        {
            int pick = MBRandom.RandomInt(Talk.Length);
            if (pick == _lastTalk) pick = (pick + 1) % Talk.Length;
            _lastTalk = pick;
            return Talk[pick];
        }
    }
}
