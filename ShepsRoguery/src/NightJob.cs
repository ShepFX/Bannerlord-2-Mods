using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace ShepsRoguery
{
    public enum JobKind { Assassinate, Strongroom, Eavesdrop, Plant, Sabotage }
    public enum Outcome { Success, GaveUp, Spoiled, Alarm, KnockedOut, NoScene }
    public enum Mischief { Stores, Well, Walls, Mutiny }

    /// <summary>One night's work, from the moment it is chosen until its consequences are settled. </summary>
    public class NightJob
    {
        public JobKind Kind;
        public Settlement Place;
        public Hero Target;                                      // the victim, or whoever takes the blame
        public Mischief Mischief;
        public int Difficulty, Guards;
        public bool Cased, NoWayIn;                              // NoWayIn: the scene could not be used
        public float Severity = 1f;                              // of the crime, if the player is caught
        public Spot Spot;
        public List<string> Pockets = new List<string>();        // what other people had on them, as codes: gold:120, loot:800, papers, gossip, friend

        public string Write()
        {
            return string.Join("|", new[] { ((int)Kind).ToString(), Place.StringId, Target?.StringId ?? "", ((int)Mischief).ToString(), Difficulty.ToString(), Guards.ToString(),
                Cased ? "1" : "0", NoWayIn ? "1" : "0", Severity.ToString(CultureInfo.InvariantCulture), ((int)Spot).ToString(), string.Join(",", Pockets) });
        }

        /// <summary>Null if the place or the person is no longer there.</summary>
        public static NightJob Read(string[] p)
        {
            if (p.Length < 9) return null;
            int.TryParse(p[0], out int kind); int.TryParse(p[3], out int mischief); int.TryParse(p[4], out int difficulty); int.TryParse(p[5], out int guards);
            if (!float.TryParse(p[8], NumberStyles.Float, CultureInfo.InvariantCulture, out float severity)) severity = 1f;
            var job = new NightJob
            {
                Kind = (JobKind)kind, Place = Settlement.Find(p[1]), Target = p[2] == "" ? null : Hero.Find(p[2]), Mischief = (Mischief)mischief,
                Difficulty = difficulty, Guards = Math.Max(1, guards), Cased = p[6] == "1", NoWayIn = p[7] == "1", Severity = severity
            };
            if (p.Length > 9 && int.TryParse(p[9], out int spot)) job.Spot = (Spot)spot;
            if (p.Length > 10) job.Pockets = p[10].Split(',').Where(c => c != "").ToList();
            bool needsTarget = job.Kind == JobKind.Assassinate || job.Kind == JobKind.Plant;
            return job.Place == null || (needsTarget && job.Target == null) ? null : job;
        }

        /// <summary>How contracts and the rest of the mod know this job.</summary>
        public string News
        {
            get
            {
                switch (Kind)
                {
                    case JobKind.Assassinate: return "assassinate";
                    case JobKind.Strongroom: return "strongroom";
                    case JobKind.Eavesdrop: return "eavesdrop";
                    case JobKind.Plant: return "plant";
                    default: return "sabotage";
                }
            }
        }

        public string Title
        {
            get
            {
                switch (Kind)
                {
                    case JobKind.Assassinate: return "The death of " + Target.Name;
                    case JobKind.Strongroom: return Place.IsVillage ? "The taxes of " + Place.Name : "The strongroom of " + Place.Name;
                    case JobKind.Eavesdrop: return "Whispers in " + Place.Name;
                    case JobKind.Plant: return "A letter for " + Target.Name;
                    default: return "Mischief in " + Place.Name;
                }
            }
        }

        public string GoalName
        {
            get
            {
                switch (Kind)
                {
                    case JobKind.Assassinate: return "Kill " + Target.Name;
                    case JobKind.Strongroom: return Place.IsVillage ? "Rob the tax collector" : "Take the steward's keys";
                    case JobKind.Eavesdrop: return "Listen";
                    case JobKind.Plant: return "Plant the letter";
                    default: return "Get past the watchman";
                }
            }
        }

        public string GoalText
        {
            get
            {
                string where = NightPlaces.Where(this);
                switch (Kind)
                {
                    case JobKind.Assassinate: return "Find " + Target.Name + " " + where + " and strike without raising the alarm.";
                    case JobKind.Strongroom: return Place.IsVillage ? "Find the tax collector " + where + " and take his bag." : "Find the steward " + where + " and take his keys.";
                    case JobKind.Eavesdrop: return "Find the two men talking " + where + ". Stay close enough to hear, but not too close.";
                    case JobKind.Plant: return "Find the messenger " + where + " and slip the forged letter into his satchel.";
                    default: return "Find the watchman " + where + " and take the keys to what you came to ruin.";
                }
            }
        }

        /// <summary>For jobs with a second stop: what it is, and what to do there.</summary>
        public string SecondStop { get { return Kind == JobKind.Sabotage ? "Side door" : Place.IsVillage ? "Hidden chest" : "Strongbox"; } }
        public string SecondText { get { return Kind == JobKind.Sabotage ? "The key fits a side door. Reach it, and wait there while you see to the rest." : "The key fits a chest. Reach it, and wait there while you empty it."; } }

        public string TargetName
        {
            get
            {
                return Kind == JobKind.Assassinate ? Target.Name.ToString() : Kind == JobKind.Eavesdrop ? "Two men talking" : Kind == JobKind.Strongroom ? (Place.IsVillage ? "Tax collector" : "Steward")
                    : Kind == JobKind.Plant ? "Messenger" : "Watchman";
            }
        }
        public string ActionText { get { return Kind == JobKind.Plant ? "Slip the letter into his satchel" : Kind == JobKind.Strongroom && Place.IsVillage ? "Take his bag" : "Lift the keys"; } }

        public string WayOut { get { return Spot == Spot.Streets ? "Any door will do, or hold Tab to leave once nobody is near." : Spot == Spot.Village ? "Hold Tab to leave once nobody is near." : "Get to the door."; } }

        public string DoneText
        {
            get
            {
                switch (Kind)
                {
                    case JobKind.Strongroom: return (Place.IsVillage ? "The tax money is yours. " : "The silver is yours, and the sacks are heavy. ") + WayOut;
                    case JobKind.Plant: return "The letter is in his satchel. " + WayOut;
                    default: return "You did what you came to do. " + WayOut;
                }
            }
        }
    }
}
