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
    /// <summary>What kind of job is under way, so that only complications that make sense turn up.</summary>
    [Flags]
    public enum On { Town = 1, Village = 2, House = 4, Talking = 8, Market = 16, Herd = 32, Crowd = 64, Night = 128 }

    /// <summary>How a job starts today: what the player sees, and what that does to the odds and the takings.</summary>
    public class Scene
    {
        public string Text;
        public int Odds;
        public float Worth;
        public Scene(string text, int odds = 0, float worth = 1f) { Text = text; Odds = odds; Worth = worth; }

        /// <summary>The scene, and what it changes today.</summary>
        public string Told(string gain = "Takings")
        {
            var today = new List<string>();
            if (Odds != 0) today.Add("Chance " + Odds.ToString("+0;-0") + "%");
            int more = (int)Math.Round((Worth - 1f) * 100f);
            if (more != 0) today.Add(gain + " " + more.ToString("+0;-0") + "%");
            return Text + (today.Count == 0 ? "" : "\n\nToday: " + string.Join(". ", today) + ".");
        }
    }

    /// <summary>A job in progress, while something unexpected is happening to it.</summary>
    public class Twist
    {
        public Settlement Place;
        public int Chance;
        public float Bonus = 1f;                                 // scales what the job brings in
        public Action<Twist> Go;
        public Action Stop;
        public string Title = "";

        private static int Clamp(int chance) { return Math.Max(5, Math.Min(95, chance)); }
        private void On() { Ui.Try("carrying on with a job", () => Go(this)); }

        /// <summary>Carry on, with better or worse odds. The label shows the new chance.</summary>
        public Choice Do(string label, string hint, int odds, float bonus = 1f, Action also = null, bool enabled = true)
        {
            int after = Clamp(Chance + odds);
            return new Choice(label + " (job: " + after + "%)", hint, () => { also?.Invoke(); Chance = after; Bonus *= bonus; On(); }, enabled);
        }

        /// <summary>Try something with a skill first. Whichever way it goes, the job carries on.</summary>
        public Choice Test(string label, SkillObject skill, int basis, int good, int bad, string won, string lost, Action onWin = null, float bonus = 1f)
        {
            int odds = Clamp(basis + Hero.MainHero.GetSkillValue(skill) / 4 + Settings.OddsBonus);
            int up = Clamp(Chance + good), down = Clamp(Chance - bad);
            return new Choice(label + " (" + skill.Name + ": " + odds + "%)", "If it works, the job goes to " + up + "%. If not, " + down + "%.", () =>
            {
                bool ok = Ledger.Roll(odds);
                Hero.MainHero.AddSkillXp(skill, ok ? 50f : 20f);
                if (ok) { onWin?.Invoke(); Bonus *= bonus; }
                Chance = ok ? up : down;
                Ui.Panel(Title, On, (ok ? "It works. Your chance at the job is now " : "It does not work. Your chance at the job is now ") + Chance + "%.", ok ? won : lost);
            });
        }

        public Choice Quit(string label = "Call it off", string hint = "You leave with nothing, and nobody the wiser.", Action also = null)
        {
            return new Choice(label, hint, () => { also?.Invoke(); Ui.Try("calling off a job", Stop); });
        }
    }

    /// <summary>Keeps the same job from playing out the same way twice.</summary>
    public static class Variety
    {
        private class Card
        {
            public string Id, Title, Text;
            public On[] Where;                                   // any of these; each needs all of its flags
            public Func<Twist, Choice[]> Choices;
            public Func<bool> Fits;
        }

        private static Ledger L { get { return Ledger.Current; } }
        private static Hero Me { get { return Hero.MainHero; } }

        /// <summary>One of the options that has not come up lately. Once all have, it starts again. The last one never comes up twice in a row.</summary>
        internal static int Deal(string deck, IList<string> ids)
        {
            string seen = "seen:" + deck + ":", latest = "last:" + deck + ":";
            string last = L.Held(latest).FirstOrDefault();
            List<int> all = Enumerable.Range(0, ids.Count).ToList();
            List<int> fresh = all.Where(i => ids[i] != last && !L.Holds(seen + ids[i])).ToList();
            if (fresh.Count == 0)
            {
                foreach (string id in ids) L.Drop(seen + id);
                fresh = all.Where(i => ids[i] != last).ToList();
                if (fresh.Count == 0) fresh = all;
            }
            string pick = ids[fresh[MBRandom.RandomInt(fresh.Count)]];
            if (last != null) L.Drop(latest + last);
            L.Hold(seen + pick, 60);
            L.Hold(latest + pick, 60);
            return ids.IndexOf(pick);
        }

        private static string Today(string job) { return "today:" + job + ":" + Settlement.CurrentSettlement?.StringId + ":"; }

        /// <summary>How things look today. It stays the same for the day, so that walking away and coming back does not help.</summary>
        public static Scene Open(string job, params Scene[] scenes)
        {
            string was = L.Held(Today(job)).FirstOrDefault();
            if (was != null && int.TryParse(was, out int same) && same < scenes.Length) return scenes[same];
            int pick = Deal("open:" + job, Enumerable.Range(0, scenes.Length).Select(i => i.ToString()).ToList());
            L.Hold(Today(job) + pick, 0);
            return scenes[pick];
        }

        /// <summary>The job has begun, so the next time will look different.</summary>
        public static void Begun(string job) { foreach (string i in L.Held(Today(job))) L.Drop(Today(job) + i); }

        /// <summary>Something unexpected, more often than not. Then the job goes on, or stops if the player calls it off.</summary>
        public static void Maybe(Settlement place, On job, int chance, Action<Twist> go, Action stop, bool always = false)
        {
            var twist = new Twist { Place = place, Chance = chance, Go = go, Stop = stop };
            List<Card> fits = Fitting(job);
            if (fits.Count == 0 || (!always && !Ledger.Roll(65))) { go(twist); return; }
            Show(fits, twist);
        }

        private static List<Card> Fitting(params On[] jobs)
        {
            return Cards.Where(c => jobs.Any(job => c.Where.Any(w => (job & w) == w)) && (c.Fits == null || c.Fits())).ToList();
        }

        private static void Show(List<Card> fits, Twist twist)
        {
            Card card = fits[Deal("twist", fits.Select(c => c.Id).ToList())];
            twist.Title = card.Title;
            Ui.Ask(card.Title, card.Text + "\n\nYour chance at the job is " + twist.Chance + "%.", card.Choices(twist), false);
        }

        // ---- Small helpers for the cards

        private static void Spend(int gold) { GiveGoldAction.ApplyBetweenCharacters(Me, null, Math.Min(gold, Me.Gold), true); }
        private static void Gain(int gold) { GiveGoldAction.ApplyBetweenCharacters(null, Me, gold); }
        private static ItemObject Meat { get { return StreetTools.Item("meat"); } }
        private static bool HasMeat { get { return Meat != null && MobileParty.MainParty.ItemRoster.GetItemNumber(Meat) > 0; } }
        private static void Neighbours(Settlement s, int relation)
        {
            foreach (Hero n in s.Notables.ToList()) ChangeRelationAction.ApplyPlayerRelation(n, relation, true, false);
        }

        private static readonly On[] AnyHouse = { On.House }, AnyTalk = { On.Talking }, Herds = { On.Herd }, Nights = { On.Night }, Markets = { On.Market }, Crowds = { On.Crowd };

        private static readonly List<Card> Cards = new List<Card>
        {
            // ---------------------------------------------------------------- houses
            new Card { Id = "dog", Where = AnyHouse, Title = "A dog in the hall", Text = "A big dog is lying across the hallway. It opens one eye, looks at you, and starts to growl.", Choices = t => new[]
            {
                t.Do("Give it some meat", HasMeat ? "Uses one meat from your baggage." : "You have no meat with you.", 15, 1f, () => MobileParty.MainParty.ItemRoster.AddToCounts(Meat, -1), HasMeat),
                t.Test("Step over it", DefaultSkills.Athletics, 40, 8, 15, "You step over the dog. It goes back to sleep.", "You tread on its tail. It barks twice before it settles."),
                t.Do("Go another way round", "Slower, and noisier.", -8),
                t.Quit()
            } },
            new Card { Id = "rival", Where = AnyHouse, Title = "Somebody got here first", Text = "There is another thief in the house. She has a sack in one hand and a finger to her lips.", Choices = t => new[]
            {
                t.Do("Share the job with her", "Much safer, but you only get half.", 20, 0.5f, () => L.AddStanding(1)),
                t.Test("Scare her off", DefaultSkills.OneHanded, 45, 5, 12, "She drops her sack and leaves by the window. What was in it is yours now.", "She throws a jug at you. It breaks, loudly.", null, 1.3f),
                t.Quit("Leave it to her", "Thieves remember a kindness. Standing: +2.", () => L.AddStanding(2))
            } },
            new Card { Id = "owner", Where = new[] { On.Town | On.House }, Title = "The owner is back", Text = "A key turns in the front door. The owner has come home early, and he is whistling.", Choices = t => new[]
            {
                t.Test("Hide until he is asleep", DefaultSkills.Roguery, 40, 10, 15, "You spend an hour in a cupboard. He goes to bed, and he snores.", "You sneeze. The whistling stops, and he goes to look for a candlestick."),
                t.Test("Greet him like an old friend", DefaultSkills.Charm, 25, 15, 20, "He cannot remember your name and is too embarrassed to say so. He offers you the guest room.", "He asks how you got in. You do not have a good answer ready."),
                t.Do("Grab what is near and hurry", "You get less, but you get it quickly.", 5, 0.6f)
            } },
            new Card { Id = "hidden", Where = AnyHouse, Title = "A hollow wall", Text = "One of the wall panels sounds hollow when you brush against it. There is something behind it.", Choices = t => new[]
            {
                t.Do("Open it", "Takes time and makes noise, but there could be a good deal more in it for you.", -12, 1.7f),
                t.Do("Leave it alone", "Stick to the plan.", 0)
            } },
            new Card { Id = "lovers", Where = AnyHouse, Title = "Two people in the pantry", Text = "You open the pantry door on a young couple. They are not supposed to be here either, and they look more frightened than you are.", Choices = t => new[]
            {
                t.Do("Agree that nobody saw anybody", "They will even keep watch for you.", 12),
                t.Do("Ask for 200 denars to keep quiet", "They pay, but they will not help you.", -8, 1f, () => Gain(200)),
                t.Quit("Close the door and leave", "You leave with nothing, and so do they.")
            } },
            new Card { Id = "baby", Where = AnyHouse, Title = "A crying baby", Text = "A baby wakes up and starts to cry. In a moment, somebody will come to see what is wrong.", Choices = t => new[]
            {
                t.Test("Rock the cradle", DefaultSkills.Charm, 45, 12, 10, "The baby looks at you, thinks about it, and goes back to sleep.", "The baby looks at you and cries harder."),
                t.Do("Work faster", "You will have to leave some things behind.", -3, 0.8f),
                t.Quit()
            } },
            new Card { Id = "locked", Where = AnyHouse, Title = "A second lock", Text = "Behind the first door is a second one, with a much newer lock.", Choices = t => new[]
            {
                t.Do("Use a set of lockpicks on it", L.Has(Gear.Lockpicks) > 0 ? "Uses up one set of lockpicks." : "You have no lockpicks.", 12, 1.2f, () => L.Use(Gear.Lockpicks), L.Has(Gear.Lockpicks) > 0),
                t.Test("Force it with your shoulder", DefaultSkills.Athletics, 35, 0, 18, "It gives way with one crack, just as a cart rattles past outside.", "It gives way at the third try. Everybody in the street heard all three.", null, 1.2f),
                t.Do("Take only what is on this side", "Safe, and not much.", 10, 0.5f)
            } },

            // ---------------------------------------------------------------- talking people into things
            new Card { Id = "knows", Where = AnyTalk, Title = "Somebody knows your face", Text = "A man is staring at you. \"Have we met?\" he says, loudly. \"I am sure we have met.\"", Choices = t => new[]
            {
                t.Test("Deny it with a smile", DefaultSkills.Charm, 35, 10, 15, "You remind him of his cousin, he decides. He buys you a drink.", "Now he remembers where. He starts telling the person next to him."),
                t.Do("Buy his silence for 150 denars", "He remembers that he remembers nothing.", 5, 1f, () => Spend(150), Me.Gold >= 150),
                t.Quit("Leave before he remembers")
            } },
            new Card { Id = "expert", Where = AnyTalk, Title = "An awkward question", Text = "An old woman at the back puts up her hand. She has a question. It is a very good question.", Choices = t => new[]
            {
                t.Test("Answer it with great confidence", DefaultSkills.Charm, 35, 12, 14, "Your answer makes no sense, but you say it so well that everybody nods.", "She has a second question. It is even better than the first."),
                t.Test("Change the subject", DefaultSkills.Roguery, 40, 6, 8, "You ask about her grandchildren. She has eleven. The question is forgotten.", "She does not want to talk about her grandchildren. She wants an answer."),
                t.Do("Say you will come back to that", "People notice when you do not.", -10)
            } },
            new Card { Id = "partner", Where = AnyTalk, Title = "An offer of help", Text = "A well-dressed stranger falls into step beside you. \"I know what you are doing,\" she says quietly. \"It goes better with two.\"", Choices = t => new[]
            {
                t.Do("Work with her", "She is good at this. She also takes a third.", 18, 0.67f, () => L.AddStanding(1)),
                t.Do("Say you work alone", "She shrugs and wishes you luck.", 0),
                t.Test("Ask her to prove it first", DefaultSkills.Roguery, 35, 18, 5, "She hands you back your own purse. She will help, and she does not even want a share.", "She laughs at you and leaves, and a few heads turn.")
            } },
            new Card { Id = "rain", Where = new[] { On.Talking, On.Market }, Title = "A sudden downpour", Text = "The sky opens. Everybody runs for shelter, and suddenly you are packed under one small roof with a crowd of strangers.", Choices = t => new[]
            {
                t.Do("Make use of it", "Close together, in a hurry, and nobody looking where they are going.", 10),
                t.Do("Wait for it to pass", "Fewer people about afterwards, so less to gain, but fewer eyes as well.", 15, 0.75f)
            } },
            new Card { Id = "poor", Where = new[] { On.Village | On.Talking, On.Village | On.House }, Title = "A bad year", Text = "The children here are thin. The harvest failed, and everybody is pretending that it did not.", Choices = t => new[]
            {
                t.Do("Take only half", "You get half, and relations here improve a little.", 5, 0.5f, () => Neighbours(t.Place, 2)),
                t.Do("Business is business", "You take all of it. Your name for mercy suffers.", 0, 1f, () => TraitLoss()),
                t.Quit("Leave them alone, and leave 200 denars", Me.Gold >= 200 ? "Costs 200 denars. Relations here improve." : "You do not have 200 denars, so you only leave.", () => { if (Me.Gold >= 200) { Spend(200); Neighbours(t.Place, 5); } })
            } },
            new Card { Id = "wedding", Where = new[] { On.Village | On.House, On.Herd }, Title = "A wedding", Text = "The whole village is at a wedding. There is music, a great deal of beer, and nobody at home.", Choices = t => new[]
            {
                t.Do("Work while they dance", "You will never have it easier.", 18),
                t.Do("Join in first (50 denars for a gift)", "Relations here improve, and nobody will suspect a guest.", 10, 1f, () => { Spend(50); Neighbours(t.Place, 2); }, Me.Gold >= 50),
                t.Quit("Just enjoy the wedding", "Your men could use an evening off. Party morale improves.", () => StreetTools.Morale(5f))
            } },

            new Card { Id = "listener", Where = new[] { On.Town | On.Talking }, Title = "A guard is listening", Text = "A guard has sat down close by. He has stopped drinking, and he is listening to every word you say.", Choices = t => new[]
            {
                t.Test("Invite him to join you", DefaultSkills.Charm, 35, 14, 14, "He nods at everything you say. People trust you more with a guard beside you.", "He joins you, and he has questions."),
                t.Do("Lower your voice", "It looks a little suspicious.", -6),
                t.Quit("Finish your drink and leave")
            } },
            new Card { Id = "bard", Where = new[] { On.Town | On.Talking }, Title = "Professional advice", Text = "A storyteller has been listening to you. \"That is a good lie,\" he whispers, \"but you tell it badly.\"", Choices = t => new[]
            {
                t.Do("Pay him 100 denars to help", "He is very good.", 14, 1.15f, () => Spend(100), Me.Gold >= 100),
                t.Do("Ask for one free tip", "\"Fewer details,\" he says.", 4),
                t.Do("Tell him to go away", "He tells a few people what you are up to.", -8)
            } },
            new Card { Id = "collector", Where = new[] { On.Village | On.Talking }, Title = "The real tax collector", Text = "A thin man on a mule rides in. He has a ledger, a seal and a tired face. He is the real tax collector.", Choices = t => new[]
            {
                t.Test("Say that you are his superior", DefaultSkills.Charm, 30, 18, 18, "He takes off his hat and asks if he may go home early. You say yes.", "He asks for your name, and starts to look for it in his ledger."),
                t.Do("Offer him a third", "He is paid badly. With him beside you, nobody will ask questions.", 20, 0.67f),
                t.Quit("Ride away before he sees you")
            } },
            new Card { Id = "receipt", Where = new[] { On.Village | On.Talking }, Title = "They want a receipt", Text = "The villagers will pay, but they want a receipt first. With a stamp.", Choices = t => new[]
            {
                t.Test("Draw them one", DefaultSkills.Roguery, 40, 12, 10, "It is a very fine receipt. They hang it on the wall.", "You spell the name of the king wrong. Somebody notices."),
                t.Do("Say that receipts cost extra", "They grumble, but they do pay more. If they believe you.", -8, 1.3f),
                t.Do("Refuse", "It does not look good.", -5)
            } },

            // ---------------------------------------------------------------- markets and crowds
            new Card { Id = "parade", Where = Markets, Title = "A procession", Text = "Drums. A procession comes round the corner with banners and a statue, and everybody turns to look.", Choices = t => new[]
            {
                t.Do("Work the back of the crowd", "Everybody is looking the other way.", 15),
                t.Do("Go for the rich at the front", "Fatter purses, closer to the guards.", -8, 1.8f)
            } },
            new Card { Id = "child", Where = Markets, Title = "A small colleague", Text = "A girl of about nine has been watching your hands. \"You are doing it wrong,\" she says.", Choices = t => new[]
            {
                t.Do("Ask her to show you", "She is right. You learn something.", 8, 1f, () => Ledger.Learn(80f)),
                t.Do("Give her 20 denars to go away", "She takes the money and leaves you alone.", 3, 1f, () => Spend(20), Me.Gold >= 20),
                t.Do("Send her away", "She tells her brothers, and they stand in your way all morning.", -8)
            } },
            new Card { Id = "patrol", Where = new[] { On.Market, On.Crowd }, Title = "The watch comes by", Text = "Four guards turn into the square, walking slowly and looking at faces.", Choices = t => new[]
            {
                t.Do("Wait until they have gone", "It costs you the best of the day.", 5, 0.75f),
                t.Test("Walk beside them and chat", DefaultSkills.Charm, 35, 15, 15, "You walk with them round the whole square. Nobody suspects somebody who chats with the watch.", "The sergeant asks where you are from, and does not like the answer."),
                t.Do("Carry on under their noses", "Bold.", -12, 1.2f)
            } },
            new Card { Id = "dropped", Where = Markets, Title = "A purse on the ground", Text = "There is a purse lying on the ground in front of you, with nobody near it.", Choices = t => new[]
            {
                t.Do("Pick it up", "It holds 60 denars, but people see you stoop.", -6, 1f, () => Gain(60)),
                t.Do("Shout that somebody has dropped a purse", "Everybody checks their own purse. Now you know where they all are.", 14),
                t.Do("Walk past", "It may be bait.", 0)
            } },
            new Card { Id = "auction", Where = Markets, Title = "An auction", Text = "An auctioneer climbs onto a table and starts to sell a horse. A crowd pushes in to see it.", Choices = t => new[]
            {
                t.Do("Work among the bidders", "They have brought more money than usual, and they hold on to it.", -6, 1.6f),
                t.Test("Bid against yourself in two voices", DefaultSkills.Charm, 35, 14, 10, "The whole crowd turns to look for the other bidder.", "The auctioneer asks which of you is going to pay."),
                t.Do("Stay at the edge", "Stick to the plan.", 0)
            } },
            new Card { Id = "ale", Where = Crowds, Title = "The ale runs out", Text = "The last barrel is empty, and people are starting to drift away.", Choices = t => new[]
            {
                t.Do("Buy another barrel (150 denars)", "They will stay as long as you are pouring.", 14, 1.1f, () => Spend(150), Me.Gold >= 150),
                t.Test("Blame the lord of the town", DefaultSkills.Charm, 40, 16, 8, "You tell them that the keep took the rest. They are furious.", "Somebody points out that you were the one pouring it."),
                t.Do("Start now, with whoever is left", "A smaller crowd, and a smaller result.", 0, 0.75f)
            } },
            new Card { Id = "priest", Where = Crowds, Title = "A voice of reason", Text = "An old priest walks into the middle of the crowd and asks everybody to go home quietly.", Choices = t => new[]
            {
                t.Do("Let him finish, then start again", "Some of them do go home.", 3, 0.8f),
                t.Test("Ask him who pays for his roof", DefaultSkills.Roguery, 35, 14, 12, "He has to admit that the lord of the town does. The crowd boos.", "Nobody does. It leaks. The crowd likes him even more now.")
            } },
            new Card { Id = "veteran", Where = Crowds, Title = "An angry old soldier", Text = "An old soldier with one arm climbs onto the barrel beside you. The town owes him four years of pay.", Choices = t => new[]
            {
                t.Do("Let him speak", "Every word is true, and everybody knows it.", 15, 1.3f),
                t.Do("Keep the barrel to yourself", "It was your ale, after all.", 0)
            } },
            new Card { Id = "loyal", Where = Crowds, Title = "Somebody on the other side", Text = "A big man at the front shouts that the lord of the town has always been good to him.", Choices = t => new[]
            {
                t.Test("Ask him how much he is paid to say so", DefaultSkills.Charm, 40, 12, 12, "He goes red. The crowd turns its back on him.", "He is not paid. He is the baker, and everybody likes him."),
                t.Do("Buy him a drink (30 denars)", "By the third cup he is on your side.", 6, 1f, () => Spend(30), Me.Gold >= 30),
                t.Do("Ignore him", "He keeps shouting.", -8)
            } },

            // ---------------------------------------------------------------- livestock
            new Card { Id = "bull", Where = Herds, Title = "The bull", Text = "There is a bull in this pasture. Nobody mentioned a bull. It has seen you.", Choices = t => new[]
            {
                t.Test("Stand very still", DefaultSkills.Athletics, 45, 8, 14, "It snorts, walks round you once, and loses interest.", "It charges. You climb a tree, and it takes a while before you can come down.", null),
                t.Do("Take the long way round", "Safe, but some of the animals wander off.", 3, 0.75f),
                t.Do("Take the bull as well", "Worth a lot. Not happy about it.", -18, 1.6f)
            } },
            new Card { Id = "herdboy", Where = Herds, Title = "The herd boy wakes up", Text = "What you took for a heap of blankets is the herd boy. He sits up, rubs his eyes, and looks straight at you.", Choices = t => new[]
            {
                t.Do("Give him 60 denars to go back to sleep", "More than he earns in a year.", 15, 1f, () => Spend(60), Me.Gold >= 60),
                t.Test("Tell him his father sent you", DefaultSkills.Charm, 40, 10, 15, "\"About time,\" he says, and helps you open the gate.", "\"My father is dead,\" he says, and takes a deep breath."),
                t.Quit("Wave and walk on", "You leave with nothing, and he goes back to sleep.")
            } },
            new Card { Id = "wolves", Where = Herds, Title = "Wolves", Text = "Grey shapes are moving along the edge of the trees. The herd has smelled them, and so has your horse.", Choices = t => new[]
            {
                t.Test("Drive them off", DefaultSkills.OneHanded, 45, 12, 10, "The wolves run, and the grateful herd follows you.", "They run in the end, but the noise can be heard in the village."),
                t.Do("Let the wolves take the blame", "They will have some of the herd. Nobody will look for a thief.", 15, 0.6f),
                t.Quit()
            } },
            new Card { Id = "fog", Where = new[] { On.Herd, On.Village | On.House }, Title = "Fog", Text = "A thick fog rolls in from the river. You can hardly see your own hands.", Choices = t => new[]
            {
                t.Do("Work in the fog", "Nobody can see you. You cannot see much either.", 12, 0.85f),
                t.Do("Wait for it to lift", "You do it properly, in plain sight.", -3, 1.1f)
            } },
            new Card { Id = "prize", Where = Herds, Title = "A prize animal", Text = "One of the animals has a ribbon round its neck. It has won something. Somebody loves it very much.", Choices = t => new[]
            {
                t.Do("Take it too", "It is worth a lot, and they will come after it.", -10, 1.4f, () => L.AddHeat(t.Place, 5f)),
                t.Do("Leave it behind", "Fewer people will come after you.", 3)
            } },

            // ---------------------------------------------------------------- under the keep
            new Card { Id = "drunk", Where = Nights, Title = "A drunken guard", Text = "A guard is sitting on the stairs with a jug. \"Password?\" he says. Then he frowns, because he has forgotten it himself.", Choices = t => new[]
            {
                t.Test("Tell him the password has changed", DefaultSkills.Charm, 45, 12, 14, "He thanks you. He would have been in trouble without you.", "He stands up straight, suddenly a good deal more sober."),
                t.Test("Take the keys from his belt", DefaultSkills.Roguery, 35, 18, 10, "He says good night to you as you leave with his keys.", "The keys jingle. He looks down at your hand, and then up at you."),
                t.Do("Go back and find another stair", "Slower.", -5)
            } },
            new Card { Id = "cook", Where = Nights, Title = "The cook needs a hand", Text = "The cook grabs your arm. \"You are late! Take this tray down, and do not spill it.\"", Choices = t => new[]
            {
                t.Do("Take the tray", "Nobody looks twice at a servant with a tray.", 14),
                t.Test("Say you are the new steward", DefaultSkills.Charm, 25, 22, 15, "The cook bows. People get out of your way all along the corridor.", "The cook knows the new steward. They grew up together.")
            } },
            new Card { Id = "storm", Where = Nights, Title = "A storm breaks", Text = "Thunder shakes the shutters. Half the torches have gone out, and the guards have moved inside.", Choices = t => new[]
            {
                t.Do("Move with the thunder", "Nobody can hear you, but there are more of them indoors.", 8),
                t.Test("Climb round the outside", DefaultSkills.Athletics, 35, 18, 15, "Wet stone, high wind, and a window that nobody has thought to bar.", "You slip. You catch yourself, but the shutter you caught hold of comes off.")
            } },
            new Card { Id = "voice", Where = Nights, Title = "A voice from a cell", Text = "\"I know this place,\" whispers a prisoner through the bars. \"Leave my door open, and I will tell you the way.\"", Choices = t => new[]
            {
                t.Do("Unlock the door", "He tells you the truth. By morning they will be looking for him as well.", 14, 1f, () => { L.AddHeat(t.Place, 5f); L.AddStanding(1); }),
                t.Do("Ask for the way first", "He tells you half of it.", 5),
                t.Do("Walk on", "He starts to sing, out of spite.", -8)
            } },
            new Card { Id = "change", Where = Nights, Title = "The guard is changing", Text = "Boots on the stairs. The new watch is coming down as the old one goes up, and you are standing between them.", Choices = t => new[]
            {
                t.Test("March along with them", DefaultSkills.Roguery, 40, 15, 15, "You go down with the new watch and nobody counts heads.", "The sergeant counts heads. He counts them again."),
                t.Do("Hide behind the barrels", "It takes a while, and somebody sits on one.", -4)
            } },
            new Card { Id = "sleeper", Where = Nights, Title = "A guard who knows you", Text = "The man guarding the last door looks at you for a long moment. \"You are the one they talk about in the den,\" he says.", Fits = () => L.Rank >= 2, Choices = t => new[]
            {
                t.Do("Nod, and hold out 200 denars", "He goes to check on a noise at the other end of the passage.", 20, 1f, () => Spend(200), Me.Gold >= 200),
                t.Do("Tell him he is mistaken", "He does not believe you.", -6)
            } }
        };

        private static void TraitLoss() { TaleWorlds.CampaignSystem.CharacterDevelopment.TraitLevelingHelper.OnIncidentResolved(TaleWorlds.CampaignSystem.CharacterDevelopment.DefaultTraits.Mercy, -20); }

        public static int Count { get { return Cards.Count; } }

        /// <summary>For the test menu: every complication for this kind of place, one after another, with nothing at stake.</summary>
        public static void Rehearse(Settlement here)
        {
            On[] kinds = here.IsVillage ? new[] { On.Village | On.House, On.Village | On.Talking, On.Village | On.Herd }
                : here.IsCastle ? new[] { On.Night } : new[] { On.Town | On.House, On.Town | On.Talking, On.Town | On.Market, On.Town | On.Crowd, On.Night };
            Show(Fitting(kinds), new Twist
            {
                Place = here, Chance = 50,
                Go = t => Ui.Panel("Test", "The job would go on with a chance of " + t.Chance + "%, for " + (int)Math.Round(t.Bonus * 100f) + "% of the takings."),
                Stop = () => Ui.Panel("Test", "The job would be called off.")
            });
        }
    }
}
