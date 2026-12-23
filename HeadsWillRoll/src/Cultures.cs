using TaleWorlds.CampaignSystem;

namespace HeadsWillRoll
{
    /// <summary>How each people feels about taking heads.</summary>
    public static class Cultures
    {
        /// <summary>From 2 (a proud old custom) to -2 (an outrage).</summary>
        public static int Leniency(string cultureId)
        {
            if (!Settings.CultureReactions) return 0;
            switch (cultureId)
            {
                case "battania": return 2;
                case "sturgia": case "nord": case "khuzait": return 1;
                case "empire": return -1;
                case "vlandia": return -2;
                default: return 0;
            }
        }

        public static int Leniency(Hero hero) { return Leniency(hero?.Culture?.StringId); }

        public static When Mood(Hero hero)
        {
            if (!Settings.CultureReactions) return When.Always;
            switch (hero?.Culture?.StringId)
            {
                case "battania": return When.Battania;
                case "sturgia": case "nord": return When.Sturgia;
                case "khuzait": return When.Khuzait;
                case "aserai": return When.Aserai;
                case "empire": return When.Empire;
                case "vlandia": return When.Vlandia;
                default: return When.Always;
            }
        }
    }
}
