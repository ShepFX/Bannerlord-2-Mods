using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>A moment of being caught, for options that only one kind of person offers.</summary>
    public class Catch
    {
        public Settlement Place;
        public Action<string, string> Free;                      // lets the player go: what happened, and a remark
    }

    /// <summary>Who has caught the player. They differ in what works on them.</summary>
    public class Catcher
    {
        public string Id, Text;
        public Func<Settlement, string> Who;                     // instead of Text, when it names somebody
        public int Run, Fight, Talk;                             // added to the odds
        public float Price = 1f;
        public bool Reads = true;                                // whether papers mean anything to them
        public float Worst = 1.4f;                               // not for crimes more serious than this
        public bool Town = true, Village;
        public On Jobs;                                          // only for these kinds of job; none means any
        public string PayLabel = "Pay them off", Paid = "", Talked = "", NotTalked = "";
        public Func<Catch, Choice> Special;
        public Func<Settlement, bool> Fits;
    }

    public static class Catchers
    {
        private static Ledger L { get { return Ledger.Current; } }

        /// <summary>Whoever likes the player most, or dislikes him least.</summary>
        private static Hero Kindest(Settlement s) { return s.Notables.OrderByDescending(h => h.GetRelation(Hero.MainHero)).First(); }

        public static readonly List<Catcher> All = new List<Catcher>
        {
            new Catcher { Id = "guards", Worst = 9f, Text = "Two guards have you by the arms." },
            new Catcher { Id = "recruit", Talk = 20, Fight = 15, Price = 0.5f, Text = "It is a young guard, on his own, on his first day. His spear is shaking.",
                Talked = "He asks you not to tell his sergeant.", NotTalked = "It is his first arrest, and he is very proud of it." },
            new Catcher { Id = "captain", Worst = 9f, Talk = -10, Fight = -5, Price = 1.6f, Text = "It is the captain of the guard in person, and he looks pleased about it.",
                PayLabel = "Make the captain an offer", Paid = "He counts it twice.", NotTalked = "The captain has heard better stories this week." },
            new Catcher { Id = "veteran", Worst = 9f, Fight = -20, Talk = 8, Run = 12, Text = "It is an old soldier with a scar and a bad knee. He would be hard to beat, but he cannot run.",
                Talked = "He says that he is too old for the paperwork." },
            new Catcher { Id = "dogs", Worst = 9f, Run = -20, Text = "It is two guards with a big dog on a short chain. The dog looks faster than you.", Special = c =>
            {
                ItemObject meat = StreetTools.Item("meat");
                bool has = meat != null && MobileParty.MainParty.ItemRoster.GetItemNumber(meat) > 0;
                return new Choice("Throw the dog some meat, and run", has ? "Uses one meat from your baggage. Always works." : "You have no meat with you.", () =>
                {
                    MobileParty.MainParty.ItemRoster.AddToCounts(meat, -1);
                    c.Free("The dog stops to eat, and you get away.", "The guards are still holding on to the chain.");
                }, has);
            } },
            new Catcher { Id = "crowd", Jobs = On.Market | On.Talking | On.Crowd, Fight = -20, Talk = -8, Run = 8, Price = 0.7f, Reads = false,
                Text = "It is not the guards. It is a crowd of angry townspeople, and one of them has a rolling pin.",
                PayLabel = "Throw your coins in the air", Paid = "They are still picking up coins when you leave.", Talked = "You blamed somebody else, and they are shouting at him now.", NotTalked = "Nobody can hear you over the shouting." },
            new Catcher { Id = "owner", Jobs = On.House | On.Market, Talk = 5, Price = 1.2f, Reads = false, Text = "It is the owner himself, red in the face, with half the street behind him.",
                PayLabel = "Pay for the damage", Special = c => new Choice("Give everything back and say sorry", "Always works. You keep your freedom, but thieves will laugh at you. Standing: -3.", () =>
                {
                    L.AddStanding(-3);
                    c.Free("He takes his things back and lets you go. Standing: -3.", "He was not ready for good manners.");
                }) },
            new Catcher { Id = "colleague", Talk = 10, Text = "It is a guard you have seen before: in the den, with a mug in his hand.", Fits = s => L.Rank >= 1, Special = c =>
                new Choice("Remind him where you met (100 denars)", "Always works. He does not want anybody to know that he drinks there.", () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Math.Min(100, Hero.MainHero.Gold));
                    c.Free("He takes 100 denars and lets you go.", "He tells the others that you are an old friend.");
                }, Hero.MainHero.Gold >= 100) },
            new Catcher { Id = "notable", Talk = 10, Price = 1.2f, Reads = false, Village = true, Fits = s => s.Notables.Count > 0,
                Who = s => "It is " + Kindest(s).Name + ", alone, looking more disappointed than angry.", Special = c =>
                {
                    Hero n = Kindest(c.Place);
                    return new Choice("Ask " + n.Name + " to forget it", "Always works. Your relation with " + n.Name + " falls by 10.", () =>
                    {
                        ChangeRelationAction.ApplyPlayerRelation(n, -10);
                        c.Free(n.Name + " lets you go, this once.", "");
                    });
                } },

            // ---- The countryside
            new Catcher { Id = "farmers", Worst = 9f, Town = false, Village = true, Reads = false, Price = 0.7f, Text = "It is a farmer with his four sons. They have pitchforks.",
                Paid = "They are still arguing over how to share it when you leave.", NotTalked = "The sons take turns holding you." },
            new Catcher { Id = "granny", Town = false, Village = true, Reads = false, Fight = -30, Talk = 15, Run = 10, Price = 0.4f, Text = "It is somebody's grandmother. She has a broom in one hand and your ear in the other.",
                PayLabel = "Give her something for the village", Paid = "She also gives you a slice of cake.", Talked = "She says that your mother would be ashamed of you.", NotTalked = "She has raised nine children, and knows a lie when she hears one." },
            new Catcher { Id = "militia", Town = false, Village = true, Fight = -5, Text = "It is the village militia: six men with spears, who have waited years for something to happen.",
                Talked = "They look a little disappointed." },
            new Catcher { Id = "smith", Town = false, Village = true, Reads = false, Fight = -25, Run = 20, Text = "It is the blacksmith. He is strong, but he is not quick.",
                Special = c =>
                {
                    int odds = Math.Max(10, Math.Min(85, 25 + Hero.MainHero.GetSkillValue(DefaultSkills.Athletics) / 4 + Settings.OddsBonus));
                    return new Choice("Arm-wrestle him for it (" + odds + "%)", "Athletics. If you win, you go free. If you lose, you go free and pay him up to 200 denars.", () =>
                    {
                        bool ok = Ledger.Roll(odds);
                        int lost = ok ? 0 : Math.Min(200, Hero.MainHero.Gold);
                        Hero.MainHero.AddSkillXp(DefaultSkills.Athletics, 60f);
                        if (lost > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, lost);
                        c.Free(ok ? "You win, and he lets you go." : "You lose" + (lost > 0 ? " and pay him " + Ui.Gold(lost) : "") + ", but he lets you go.", ok ? "He asks for another round some day." : "He says it was a good try.");
                    });
                } }
        };

        /// <summary>Somebody suitable who has not caught the player lately.</summary>
        /// <param name="job">What the player was doing. Leave it out if it was nothing special.</param>
        public static Catcher Pick(Settlement place, float severity, On job = 0)
        {
            List<Catcher> fits = All.Where(c => (place.IsVillage ? c.Village : c.Town) && severity <= c.Worst && (c.Jobs == 0 || (c.Jobs & job) != 0) && (c.Fits == null || c.Fits(place))).ToList();
            return fits[Variety.Deal("catcher", fits.Select(c => c.Id).ToList())];
        }
    }
}
