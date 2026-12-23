using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace ShepsRoguery
{
    /// <summary>Quick jobs in the streets of other people's towns and villages, settled with a roll.</summary>
    public class StreetBehavior : CampaignBehaviorBase, IHasScenarios
    {
        private const string Street = "sr_street", Countryside = "sr_village";
        private const int RustleHard = 32, TaxHard = 42, HeadmanHard = 38;   // villages are seldom on the alert, so the jobs themselves are harder

        private static Ledger L { get { return Ledger.Current; } }
        private static Settlement Here { get { return Settlement.CurrentSettlement; } }

        public override void RegisterEvents() { CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus); }

        public override void SyncData(IDataStore store) { }   // cooldowns and heat live in the ledger

        // ---- Menus -----------------------------------------------------------------------------------------

        private void AddMenus(CampaignGameStarter s)
        {
            s.AddGameMenuOption("town", "sr_street_open", "{=!}Work the streets", args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                return Workable(Here) && Here.IsTown;
            }, args => GameMenu.SwitchToMenu(Street), false, 6);
            s.AddGameMenu(Street, "{=!}{SR_STREET_TEXT}", InitStreet, GameMenu.MenuOverlayType.SettlementWithBoth);
            Job(s, Street, "pickpocket", "Pick pockets in the market", 10, 2, "Small coins. After each purse you can stop, or push your luck.", Pickpocket);
            Job(s, Street, "burgle", "Burgle a house", 25, 10, "Choose a house and a way in. Lockpicks and rope both help.", Burgle);
            Job(s, Street, "con", "Con a merchant", 25, 7, "Sell a merchant something that does not exist. Uses Charm as well as Roguery.", Con, CharmHelps);
            Job(s, Street, "rumours", "Spread rumours about the owner", 15, 10, "Lowers loyalty. Easier if the town's owner is your enemy.", Rumours, WarHelps);
            Job(s, Street, "unrest", "Stir up unrest", 40, 21, "Lowers loyalty and security a good deal. Costs 500 denars in ale.", Unrest, WarHelps, () => Hero.MainHero.Gold >= 500, "You need 500 denars for ale.");
            Back(s, Street, "town", "Back to the town centre");

            s.AddGameMenuOption("village", "sr_village_open", "{=!}Look for easy pickings", args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                return Workable(Here) && Here.IsVillage && Here.Village.VillageState == Village.VillageStates.Normal;
            }, args => GameMenu.SwitchToMenu(Countryside), false, 4);
            s.AddGameMenu(Countryside, "{=!}{SR_VILLAGE_TEXT}", InitVillage, GameMenu.MenuOverlayType.SettlementWithBoth);
            Job(s, Countryside, "rustle", "Rustle livestock", RustleHard, 10, "Real animals, straight into your baggage. The village grows poorer.", Rustle);
            Job(s, Countryside, "taxman", "Collect a tax that does not exist", TaxHard, 21, "Uses Charm as well as Roguery. Forged papers help.", TaxMan, () => CharmHelps() + (L.Has(Gear.Papers) > 0 ? 15 : 0));
            Job(s, Countryside, "headman", "Burgle the headman's house", HeadmanHard, 14, "The village's savings are in there, and so is a full pantry.", Headman);
            Back(s, Countryside, "village", "Leave them in peace");
        }

        /// <summary>Not at home, and not while the walls are on fire.</summary>
        private static bool Workable(Settlement s)
        {
            return s != null && L != null && s.OwnerClan != Clan.PlayerClan && s.SiegeEvent == null && !Hero.MainHero.IsPrisoner;
        }

        private static int CharmHelps() { return Hero.MainHero.GetSkillValue(DefaultSkills.Charm) / 8; }
        private static int WarHelps() { return Here?.MapFaction != null && Here.MapFaction.IsAtWarWith(Clan.PlayerClan.MapFaction) ? 10 : 0; }

        private static string Key(string job, Settlement place) { return "busy:" + job + ":" + (place == null ? "" : place.StringId); }

        private static void Job(CampaignGameStarter s, string menu, string id, string label, int difficulty, int restDays, string about, Action<int> run,
            Func<int> helps = null, Func<bool> affordable = null, string why = "")
        {
            string slot = "SR_ODDS_" + id.ToUpperInvariant();
            s.AddGameMenuOption(menu, "sr_do_" + id, "{=!}" + label + " ({" + slot + "}%)", args =>
            {
                if (!Workable(Here)) return false;
                args.optionLeaveType = GameMenuOption.LeaveType.SneakIn;
                Ui.Set(slot, L.Chance(Here, difficulty, helps == null ? 0 : helps()).ToString());
                int days = L.DaysLeft(Key(id, Here));
                string tip = about;
                if (L.Holds(Key(id, Here))) { args.IsEnabled = false; tip = "Too soon. People here still remember the last time. Days to wait: " + Math.Max(1, days + 1) + "."; }
                else if (Hero.MainHero.IsWounded) { args.IsEnabled = false; tip = "You are in no state for this."; }
                else if (affordable != null && !affordable()) { args.IsEnabled = false; tip = why; }
                args.Tooltip = new TextObject("{=!}" + tip);
                return true;
            }, args => Ui.Try("working the streets", () =>
            {
                L.Hold(Key(id, Here), Math.Max(0, restDays - 1));
                run(L.Chance(Here, difficulty, helps == null ? 0 : helps()));
            }));
        }

        private static void Back(CampaignGameStarter s, string menu, string to, string label)
        {
            s.AddGameMenuOption(menu, menu + "_back", "{=!}" + label, args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                return true;
            }, args => GameMenu.SwitchToMenu(to), true);
        }

        private static void InitStreet(MenuCallbackArgs args)
        {
            Backdrop(args);
            Ui.Set("SR_STREET_TEXT", Mood("The streets of " + (Here?.Name.ToString() ?? "the town") + ". Full purses, open windows, and not enough guards to watch them all."));
        }

        private static void InitVillage(MenuCallbackArgs args)
        {
            Backdrop(args);
            Ui.Set("SR_VILLAGE_TEXT", Mood((Here?.Name.ToString() ?? "The village") + " has animals, a little money, and no guards. The villagers look after themselves."));
        }

        private static string Mood(string opening)
        {
            if (Here == null || L == null) return opening;
            return opening + "\n \n" + (Here.IsVillage ? "The villagers are " + VillageWord(L.Heat(Here)) + (L.Cased(Here) ? ", and you know who is where, and when." : ".")
                    : "The watch is " + Rules.HeatWord(L.Heat(Here)) + (L.Cased(Here) ? ", and you know their rounds." : "."))
                + "\nYou are known as: " + L.RankName + ". Lockpicks: " + L.Has(Gear.Lockpicks) + ". Rope: " + L.Has(Gear.Rope)
                + ". Forged papers: " + L.Has(Gear.Papers) + ".\nStolen goods for a fence: " + Ui.Gold(L.Loot) + ".";
        }

        private static string VillageWord(float heat)
        {
            return heat < 5 ? "calm" : heat < 25 ? "a little curious about you" : heat < 50 ? "keeping an eye on strangers" : heat < 75 ? "counting their animals every hour" : "waiting for you with pitchforks";
        }

        private static void Backdrop(MenuCallbackArgs args)
        {
            string mesh = Here?.SettlementComponent?.WaitMeshName;
            if (!string.IsNullOrEmpty(mesh)) args.MenuContext.SetBackgroundMeshName(mesh);
        }

        /// <summary>Shows the new numbers, if the player is still standing in one of these menus.</summary>
        private static void Refresh()
        {
            string open = Campaign.Current?.CurrentMenuContext?.GameMenu?.StringId;
            if (Here != null && (open == Street || open == Countryside)) GameMenu.SwitchToMenu(open);
        }

        private static float Wealth(Settlement s) { return Math.Max(0.5f, Math.Min(2f, (s?.Town?.Prosperity ?? 3000f) / 4000f)); }

        private static void Pay(int gold) { if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, gold, true); }

        private static void Done(string job, Settlement place, float xp, int standing, float heat)
        {
            Ledger.Learn(xp);
            L.AddHeat(place, heat);
            News.Report(job, place);
            L.AddStanding(standing);
        }

        // ---- Shared by all jobs --------------------------------------------------------------------------------

        private static int Clamp(int chance) { return Math.Max(5, Math.Min(95, chance)); }
        private static T Any<T>(params T[] some) where T : class { return StreetTools.AnyOf(some); }

        /// <summary>Once in a while, something goes far better than planned.</summary>
        private static bool Lucky { get { return Ledger.Roll(8); } }

        /// <summary>Something unexpected may happen now. Then the job goes on, unless the player calls it off.</summary>
        private static void GoOn(string job, Settlement place, On kind, int chance, Action<Twist> go)
        {
            Variety.Begun(job);
            Variety.Maybe(place, kind, chance, go, () => CalledOff(job, place));
        }

        private static void CalledOff(string job, Settlement place)
        {
            L.Drop(Key(job, place));
            L.Hold(Key(job, place), 1);
            Ui.Panel("Called off", "You gave up the job. You got nothing, but nobody is looking for you.", "You can try this here again in two days.");
            Refresh();
        }

        /// <summary>The player has not started yet, so nothing is lost.</summary>
        private static Action NeverMind(string job, Settlement place) { return () => { L.Drop(Key(job, place)); Refresh(); }; }

        // ---- Pickpocketing: stop, or push your luck ------------------------------------------------------------

        private class Mark
        {
            public string Who, Hint;
            public int Odds;
            public float Worth;
            public Mark(string who, string hint, int odds, float worth) { Who = who; Hint = hint; Odds = odds; Worth = worth; }
        }

        private void Pickpocket(int chance)
        {
            Settlement town = Here;
            Scene today = Variety.Open("pickpocket",
                new Scene("It is an ordinary day at the market. Nobody is paying attention to you."),
                new Scene("A caravan has just come in, and the market is packed.", 8, 1.1f),
                new Scene("Two fishwives are having a loud argument, and everybody is watching them.", 12),
                new Scene("It is cold. Everybody is wrapped in a heavy cloak, and the purses are somewhere underneath.", -8, 1.3f),
                new Scene("The garrison was paid today, and the soldiers are spending it.", -3, 1.4f),
                new Scene("There are only a few people about, and they have time to look at each other.", -6, 0.9f));
            Mark easy = Any(new Mark("a farmer who is counting his coins out loud", "Easy, and not worth much.", 10, 0.7f), new Mark("a pilgrim who is looking up at the towers", "Easy, and not worth much.", 8, 0.8f), new Mark("a man asleep on a bench", "Easy, and not worth much.", 12, 0.6f)),
                 fair = Any(new Mark("a man arguing about the price of turnips", "A fair risk for a fair purse.", 0, 1f), new Mark("a lady trying on hats", "A fair risk for a fair purse.", -2, 1.2f), new Mark("a pie seller with a full apron", "A fair risk for a fair purse.", 2, 0.95f)),
                 hard = Any(new Mark("a gambler on a lucky day", "Risky. He is guarding his winnings.", -10, 1.8f), new Mark("a steward shopping for the keep", "Risky. He has a guard with him.", -14, 2.3f), new Mark("a jeweller on his way home", "Risky. He keeps one hand on his purse.", -12, 2f));
            Ui.Ask("The market", today.Told() + "\n\nWhose purse do you go for first?", new[] { easy, fair, hard }.Select(m =>
            {
                int odds = Clamp(chance + today.Odds + m.Odds);
                return new Choice(char.ToUpperInvariant(m.Who[0]) + m.Who.Substring(1) + " (" + odds + "%)", m.Hint, () =>
                {
                    Action<Twist> go = t => Purse(town, t.Chance, 0, 0, m.Who, today.Worth * m.Worth * t.Bonus, today.Worth);
                    if (Ledger.Roll(55)) GoOn("pickpocket", town, On.Town | On.Market, odds, go);
                    else { Variety.Begun("pickpocket"); go(new Twist { Place = town, Chance = odds }); }
                });
            }), true, NeverMind("pickpocket", town));
        }

        private void Purse(Settlement town, int chance, int round, int pot, string from, float worth, float later)
        {
            if (!Ledger.Roll(chance))
            {
                // Half of the failures are only a fright.
                if (Ledger.Roll(50))
                {
                    L.AddHeat(town, 3f);
                    Ledger.Learn(15f);
                    Cash(town, round, pot, "Somebody noticed, so you had to stop.", Ui.One("An old woman slapped your hand without even turning round.", "The purse was on a chain, and the chain was on a blacksmith.",
                        "A child pointed at you and said: 'Mama, that one is stealing.'"));
                    return;
                }
                Trouble.Caught(town, Ui.One("with your hand in somebody's purse", "holding a purse that is still tied to its owner", "with your fingers in the wrong pocket"), 0.5f, () =>
                {
                    if (pot > 0) Ui.Log("You lost the purses while getting away: " + Ui.Gold(pot) + ".");
                    Refresh();
                }, On.Town | On.Market);
                return;
            }

            int found = Ledger.Reward(StreetTools.Between(30, 80) * (1f + round * 0.6f) * worth * Wealth(town));
            string twist = "";
            if (round == 0 && Lucky) { found += Ledger.Reward(StreetTools.Between(500, 900)); twist = " There is a ring with a big ruby in it as well. A very lucky day."; }
            else if (Ledger.Roll(8)) { L.Add(Gear.Lockpicks, 1); twist = " You also found a set of lockpicks. You have robbed another thief."; }
            else if (Ledger.Roll(8)) { found = 1; twist = " The rest of the purse is full of buttons."; }
            else if (Ledger.Roll(5))
            {
                Hero h = StreetTools.SomeoneWithASecret(town);
                if (h != null) { L.LearnSecretOf(h); twist = " There is a letter in it, too. You now know a secret about " + h.Name + "."; }
            }
            pot += found;
            int next = Math.Max(5, chance - 9);
            string more = Ui.One("a trader with ink on his fingers", "a woman carrying two geese", "a soldier with a new pair of boots", "a man telling a long story", "a clerk in a hurry", "a bride's father", "a wine seller who has been tasting his own wine", "a man looking for his dog");
            string bye = Ui.One("You stroll out of the market whistling.", "You even buy a pie on the way out.", "Nobody will notice until supper.");
            Ui.Ask("Quick fingers", "You took " + Ui.Gold(found) + " from " + from + "." + twist + "\n\nPurses so far: " + (round + 1) + ". Total: " + Ui.Gold(pot) + ".\n\nThe next one could be " + more + ".", new[]
            {
                new Choice("One more (" + next + "%)", "The next purse should be fatter. If they catch you, you lose everything from today.", () => Purse(town, next, round + 1, pot, more, later, later)),
                new Choice("Walk away with " + Ui.Gold(pot), "No more risk.", () => Cash(town, round + 1, pot, "", bye))
            }, true, () => Cash(town, round + 1, pot, "", bye));
        }

        private void Cash(Settlement town, int purses, int pot, string why, string remark)
        {
            Pay(pot);
            for (int i = 1; i < purses; i++) News.Report("pickpocket", town);   // contracts count purses, not outings
            if (purses > 0) Done("pickpocket", town, 25f * purses, purses >= 4 ? 2 : 1, 2f + purses);
            Ui.Panel("Quick fingers", (purses == 0 ? "You got nothing, but you were not caught." : "You got away with " + Ui.Gold(pot) + " from " + purses + (purses == 1 ? " purse." : " purses.")) + (why == "" ? "" : " " + why), remark);
            Refresh();
        }

        // ---- Burglary: a house, a way in, and how greedy to be ------------------------------------------------

        private void Burgle(int chance)
        {
            Settlement town = Here;
            Scene today = Variety.Open("burgle",
                new Scene("The street is quiet. You have walked past all three houses, twice."),
                new Scene("There is a brawl at the tavern, and every guard in the quarter is busy with it.", 8),
                new Scene("Somebody else broke into a house here last week, and everybody has bought new locks.", -8),
                new Scene("It is a feast day. Most people are out, and the good silver is on the table.", 3, 1.25f),
                new Scene("It is raining hard. Nobody is out, and nobody will hear a thing.", 6),
                new Scene("The street is well lit tonight. People can see you, but you can see what is worth taking.", -6, 1.3f));
            Mark easy = Any(new Mark("The chandler's shop", "Cheap locks and a deaf owner. Not much to take.", 8, 1f), new Mark("The apothecary's shop", "The owner sleeps very well. Not much to take.", 6, 1.1f), new Mark("A house that is up for sale", "Nobody is in, and the best things are gone.", 12, 0.8f)),
                 fair = Any(new Mark("The wine merchant's house", "A strongbox, and a nephew who comes home late.", 0, 1.7f), new Mark("The money changer's house", "Good locks, and good reasons for them.", -4, 1.9f), new Mark("The bishop's guest house", "Rich guests, and only one old porter.", 2, 1.6f)),
                 hard = Any(new Mark("The tax collector's house", "Very rich, and guarded. Nobody will be sorry for him.", -14, 2.7f), new Mark("The goldsmith's house", "Very rich, with iron bars on the windows.", -16, 2.9f), new Mark("The guard captain's house", "Very rich for an honest man, and full of weapons.", -18, 3.1f));
            Ui.Ask("Whose house?", today.Told(), new[] { easy, fair, hard }.Select(m =>
            {
                int odds = Clamp(chance + today.Odds + m.Odds);
                return new Choice(m.Who + " (about " + odds + "%)", m.Hint, () => WayIn(town, m.Who, odds, m.Worth * today.Worth));
            }), true, NeverMind("burgle", town));
        }

        private void WayIn(Settlement town, string house, int chance, float worth)
        {
            int door = Clamp(chance + (L.Has(Gear.Lockpicks) > 0 ? 15 : -10));
            int roof = Clamp(chance + (L.Has(Gear.Rope) > 0 ? 12 : 0) + Hero.MainHero.GetSkillValue(DefaultSkills.Athletics) / 12 - 8);
            int front = Clamp(chance + CharmHelps() - 5);
            string guild = Ui.One("chimney inspectors", "candle testers", "cellar measurers");
            void In(int odds, string how) { GoOn("burgle", town, On.Town | On.House, odds, t => Enter(town, house, t.Chance, worth * t.Bonus, how)); }
            Ui.Ask(house, "How do you want to get in?", new[]
            {
                new Choice("Pick the back door (" + door + "%)", L.Has(Gear.Lockpicks) > 0 ? "You have lockpicks, which helps. One set may break." : "You have no lockpicks, only a bent nail.", () =>
                {
                    bool broke = L.Has(Gear.Lockpicks) > 0 && Ledger.Roll(35) && L.Use(Gear.Lockpicks);
                    In(door, broke ? "You are in. One set of lockpicks broke in the lock." : "You are in. The lock gave way with a click.");
                }),
                new Choice("Climb in through the roof (" + roof + "%)", L.Has(Gear.Rope) > 0 ? "Athletics. Your rope helps, and you keep it." : "Athletics. A rope would help.", () => In(roof, "You are in. Nobody ever bars an attic window.")),
                new Choice("Knock, and talk your way in (" + front + "%)", "Charm. You are from the guild of " + guild + ".", () => In(front, "You are in. There is no guild of " + guild + ", but nobody asked."))
            }, false);
        }

        private void Enter(Settlement town, string house, int chance, float worth, string how)
        {
            if (!Ledger.Roll(chance))
            {
                if (Ledger.Roll(40))
                {
                    L.AddHeat(town, 6f);
                    Ledger.Learn(40f);
                    Ui.Panel("Not tonight", "You got nothing, but nobody saw your face.", Ui.One("A dog barked, and then every dog in the street barked with it.", "Somebody in there was awake, and learning to play the lute.",
                        "The stairs creaked so loudly that you apologised to them.", "It turned out to be the wrong house. This one belongs to a man with four sons."));
                    Refresh();
                }
                else Trouble.Caught(town, Ui.One("halfway through a window", "in the kitchen, with silver spoons in your shirt", "on the stairs, with a candlestick in each hand"), 1f, Refresh, On.Town | On.House);
                return;
            }
            int easy = Ledger.Reward(StreetTools.Between(350, 650) * worth * Wealth(town));
            int all = Ledger.Reward(StreetTools.Between(1000, 1700) * worth * Wealth(town));
            int deeper = Clamp(chance - 5);
            Ui.Ask("Inside", how + " " + Ui.One("The front room is full of candlesticks and plates. Upstairs, somebody is snoring next to the strongbox.",
                "There is silver on the table. The strongbox is in the cellar, behind a row of barrels.", "There is a cupboard full of silver cups. The strongbox is in the study, and there is light under the door.",
                "There are good furs and a silver clasp in the hall. The strongbox is under the bed, and somebody is in the bed."), new[]
            {
                new Choice("Take the silver and go (" + Ui.Gold(easy) + " of goods)", "No more risk.", () => Haul(town, house, easy, false)),
                new Choice("Go for the strongbox too (" + deeper + "%, " + Ui.Gold(all) + " more)", "You might find useful papers in it, too. If it goes wrong, you may be caught.", () =>
                {
                    if (Ledger.Roll(deeper)) Haul(town, house, easy + all, true);
                    else if (Ledger.Roll(35)) Haul(town, house, easy, false, "You had to leave the strongbox behind, because somebody woke up.");
                    else Trouble.Caught(town, "kneeling in front of a strongbox that is not yours", 1f, Refresh, On.Town | On.House);
                })
            }, false);
        }

        private void Haul(Settlement town, string house, int goods, bool deep, string trouble = "")
        {
            string extra = "";
            if (Lucky)
            {
                int find = Ledger.Reward(StreetTools.Between(1500, 3000) * Wealth(town));
                goods += find;
                extra = "A very lucky night: behind a loose brick you found old jewels worth " + Ui.Gold(find) + ".";
            }
            else if (deep && Ledger.Roll(30))
            {
                Hero h = StreetTools.SomeoneWithASecret(town);
                if (h != null) { L.LearnSecretOf(h); extra = "You also found letters. You now know a secret about " + h.Name + "."; }
            }
            else if (deep && Ledger.Roll(25)) { L.Case(town); extra = "You also found a list of when the guards walk where. Jobs in " + town.Name + " will be easier for two weeks."; }
            L.AddLoot(goods);
            Done("burgle", town, deep ? 180f : 100f, deep ? 6 : 3, deep ? 14f : 9f);
            Ui.Panel(house, "You got away with stolen goods worth " + Ui.Gold(goods) + ". A fence will buy them." + (trouble == "" ? "" : " " + trouble), extra,
                Ui.One("You even closed the door behind you.", "Your sack clinks at every step.", "The cat saw everything, and will say nothing."));
            Refresh();
        }

        // ---- Conning a merchant ------------------------------------------------------------------------------

        private class Ware
        {
            public string Label, Hint, Triumph;
            public int Odds, Low, High;
            public Ware(string label, string hint, int odds, int low, int high, string triumph) { Label = label; Hint = hint; Odds = odds; Low = low; High = high; Triumph = triumph; }
        }

        private void Con(int chance)
        {
            Settlement town = Here;
            Scene today = Variety.Open("con",
                new Scene("Your mark is a silk merchant with new boots and an opinion about everything."),
                new Scene("Your mark is a spice trader who has been drinking since breakfast.", 10, 0.85f),
                new Scene("Your mark is a wool merchant, and he has brought his lawyer.", -10, 1.4f),
                new Scene("Your mark is a young man who has just inherited a trading house.", 6, 1.15f),
                new Scene("Your mark is a horse dealer. He lies for a living as well.", -7, 1.25f),
                new Scene("Your mark is a salt merchant who trusts nobody, except people who agree with him.", -2, 1.1f));
            Ware easy = Any(new Ware("A share in a silver mine", "The easiest to sell.", 0, 700, 1200, "He now owns a third of a hole in the ground."),
                            new Ware("A map to a buried treasure", "The easiest to sell.", 2, 650, 1150, "He has already bought a shovel."),
                            new Ware("A cure for baldness", "The easiest to sell.", 3, 600, 1100, "It is goose fat.")),
                 fair = Any(new Ware("A noble title", "Pays about twice as much.", -12, 1500, 2400, "He is now the Baron of Upper Dunnow. There is no Upper Dunnow."),
                            new Ware("A ship that is due any day now", "Pays about twice as much.", -11, 1450, 2300, "He goes down to the water every evening to look for it."),
                            new Ware("A saint's finger bone", "Pays about twice as much.", -13, 1550, 2500, "It is a chicken bone, but it has made him very happy.")),
                 hard = Any(new Ware("The town gate", "Pays a fortune, if he believes it.", -28, 3500, 5000, "He has asked if the wall is for sale, too."),
                            new Ware("The keep's wine cellar", "Pays a fortune, if he believes it.", -26, 3500, 4800, "He plans to move in on Monday."),
                            new Ware("The right to tax the river", "Pays a fortune, if he believes it.", -29, 3600, 5200, "He is standing on the bank now, shouting at a boat."));
            Ui.Ask("The mark", today.Told() + "\n\nWhat do you sell him?", new[] { easy, fair, hard }.Select(w =>
            {
                int odds = Clamp(chance + today.Odds + w.Odds);
                return new Choice(w.Label + " (" + odds + "%)", w.Hint, () => GoOn("con", town, On.Town | On.Talking, odds, t => Pitch(town, t.Chance, w, today.Worth * t.Bonus)));
            }), true, NeverMind("con", town));
        }

        private void Pitch(Settlement town, int chance, Ware ware, float worth)
        {
            if (Ledger.Roll(chance))
            {
                int gold = Ledger.Reward(StreetTools.Between(ware.Low, ware.High) * worth * Wealth(town));
                bool twice = Lucky;
                if (twice) gold *= 2;
                Pay(gold);
                Hero.MainHero.AddSkillXp(DefaultSkills.Charm, 60f);
                Done("con", town, 110f, ware.Low >= 3500 ? 12 : ware.Low >= 1400 ? 6 : 3, 8f);
                Ui.Panel("A pleasure doing business", "He believed you. You made " + Ui.Gold(gold) + ".", twice ? "A very lucky day: his brother wanted one as well, so you sold it twice." : ware.Triumph);
                Refresh();
            }
            else if (Ledger.Roll(50))
            {
                int gold = Math.Min(Hero.MainHero.Gold, 200);
                if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, gold, true);
                Ledger.Learn(40f);
                L.AddHeat(town, 2f);
                Ui.Panel("No sale", "He did not believe you, and you made nothing." + (gold > 0 ? " Then he talked you into buying a lucky charm. You lost " + Ui.Gold(gold) + "." : ""), gold > 0 ? "It does not seem to work." : "");
                Refresh();
            }
            else Trouble.Caught(town, "selling something that does not exist", 0.6f, Refresh, On.Town | On.Talking);
        }

        // ---- Rumours and unrest --------------------------------------------------------------------------------

        private class Tale
        {
            public string Label, Hint, Triumph;
            public int Odds, Loyalty, Security;
            public Tale(string label, string hint, int odds, int loyalty, int security, string triumph) { Label = label; Hint = hint; Odds = odds; Loyalty = loyalty; Security = security; Triumph = triumph; }
        }

        private void Rumours(int chance)
        {
            Settlement town = Here;
            string owner = town.OwnerClan?.Leader?.Name.ToString() ?? "the owner";
            Scene today = Variety.Open("rumours",
                new Scene("It is an ordinary evening, and the taverns are half full."),
                new Scene("Bread has gone up again, and everybody is looking for somebody to blame.", 8, 1.25f),
                new Scene(owner + " paid for a feast last week, and people are still grateful.", -10),
                new Scene("There is a singer at the tavern who is short of a song.", 0, 1.35f),
                new Scene("The taverns are packed, and you can hardly hear yourself speak.", 5),
                new Scene("There are guards at every second table tonight.", -7, 1.1f));
            Tale easy = Any(new Tale("The taxes are going up again", "Easy to believe. A small effect.", 10, 3, 0, "The baker told it to you as news."),
                            new Tale("There is something wrong with the well", "Easy to believe. A small effect.", 9, 3, 1, "Everybody is drinking beer, to be safe.")),
                 fair = Any(new Tale("The garrison has not been paid", "It makes the guards look bad, too.", 0, 4, 3, "Two guards were heard asking each other if it was true."),
                            new Tale("The granary is empty", "People will worry about the winter.", -2, 5, 0, "There is a queue outside the granary now."),
                            new Tale("The garrison is going to leave", "It makes the town feel less safe.", -1, 4, 4, "Several people have started to pack.")),
                 hard = Any(new Tale(owner + " eats cats", "Hard to believe, but everybody will repeat it.", -12, 7, 0, "People are keeping their cats indoors."),
                            new Tale(owner + " died years ago, and this is a double", "Hard to believe, but everybody will repeat it.", -13, 7, 1, "People have begun to look closely at the ears."),
                            new Tale(owner + " has lost the town at dice", "Hard to believe, but everybody will repeat it.", -12, 6, 2, "People are asking each other who the new owner is."));
            Ui.Ask("Rumours", today.Told("Effect") + "\n\nWhat do you tell people about " + owner + "?", new[] { easy, fair, hard }.Select(s =>
            {
                int odds = Clamp(chance + today.Odds + s.Odds);
                return new Choice(s.Label + " (" + odds + "%)", s.Hint, () => GoOn("rumours", town, On.Town | On.Talking, odds, t => Tell(town, t.Chance, s, today.Worth * t.Bonus)));
            }), true, NeverMind("rumours", town));
        }

        private void Tell(Settlement town, int chance, Tale tale, float worth)
        {
            if (Ledger.Roll(chance))
            {
                bool wild = Lucky;
                if (wild) worth *= 2f;
                int loyalty = StreetTools.Some(tale.Loyalty * worth), security = tale.Security == 0 ? 0 : StreetTools.Some(tale.Security * worth);
                Change(town, -loyalty, -security);
                Done("rumours", town, 80f, 3, 5f);
                Ui.Panel("Rumours", "People believe it. " + town.Name + ": loyalty -" + loyalty + (security > 0 ? ", security -" + security : "") + ".", wild ? "The story ran away with itself, and did twice as much damage as you had hoped." : tale.Triumph);
                Refresh();
            }
            else if (Ledger.Roll(60))
            {
                Ledger.Learn(30f);
                L.AddHeat(town, 4f);
                Ui.Panel("Rumours", "Nobody believed it. Nothing has changed, but the guards are a little more alert.", Ui.One("By midnight the story had come back to you, and now it was about you.", "Somebody corrected your story, point by point."));
                Refresh();
            }
            else Trouble.Caught(town, "telling lies about the lord of the town", 0.6f, Refresh, On.Town | On.Talking);
        }

        private void Unrest(int chance)
        {
            Settlement town = Here;
            Scene today = Variety.Open("unrest",
                new Scene("There is a small crowd in the square, and it is thirsty."),
                new Scene("The bakers have closed early for the third day in a row. People are already angry.", 10, 1.15f),
                new Scene("There was a feast yesterday, and everybody is still in a good mood.", -8),
                new Scene("The guards beat a carter this morning, and his friends are in the square.", 5, 1.25f),
                new Scene("It is drizzling. Fewer people than you had hoped have come.", 0, 0.8f));
            bool rich = Hero.MainHero.Gold >= 500;
            Choice Speech(string label, string hint, int change, float worth)
            {
                int odds = Clamp(chance + today.Odds + change);
                return new Choice(label + " (" + odds + "%)", hint + (rich ? " Costs 500 denars in ale." : " You need 500 denars for ale."), () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Math.Min(500, Hero.MainHero.Gold), true);
                    GoOn("unrest", town, On.Town | On.Crowd, odds, t => Stir(town, t.Chance, worth * today.Worth * t.Bonus));
                }, rich);
            }
            Ui.Ask("Unrest", today.Told("Effect") + "\n\nThe ale is free tonight. What do you talk about?", new[]
            {
                Any(Speech("Old songs, and why nobody may sing them", "The easiest, with a smaller effect.", 10, 0.7f), Speech("The smell from the tanners' yard", "The easiest, with a smaller effect.", 11, 0.65f)),
                Any(Speech("The price of bread", "Everybody has something to say about it.", 0, 1f), Speech("The new tax on doors", "Everybody has something to say about it.", 0, 1f)),
                Any(Speech("Who should really rule this town", "The most dangerous, with the biggest effect.", -12, 1.5f), Speech("What the garrison is paid, and by whom", "The most dangerous, with the biggest effect.", -11, 1.45f))
            }, true, NeverMind("unrest", town));
        }

        private void Stir(Settlement town, int chance, float worth)
        {
            if (Ledger.Roll(chance))
            {
                bool riot = Ledger.Roll(30);
                int loyalty = StreetTools.Some((riot ? 12 : 7) * worth), security = StreetTools.Some((riot ? 18 : 10) * worth), loot = Lucky ? Ledger.Reward(StreetTools.Between(1200, 2200)) : 0;
                L.AddLoot(loot);
                Change(town, -loyalty, -security);
                Done("unrest", town, 200f, riot ? 14 : 8, 15f);
                Ui.Panel(riot ? "A riot" : "Unrest", (riot ? "It turned into a riot, and nobody knows that you started it. " : "The crowd got angry, and nobody knows that you started it. ") + town.Name + ": loyalty -" + loyalty + ", security -" + security + ".",
                    loot > 0 ? "A very lucky night: somebody threw a strongbox out of the customs house, and you caught it. Stolen goods: " + Ui.Gold(loot) + " worth." : "",
                    riot ? Ui.One("The customs house is on fire. You had only asked for a song.", "Somebody has put a hat on the lord's statue. It suits him.") : Ui.One("They are throwing cabbages at the guards.", "The guards have locked themselves in, to be safe."));
                Refresh();
            }
            else if (Ledger.Roll(45))
            {
                Change(town, -2, 0);
                Ledger.Learn(60f);
                L.AddHeat(town, 6f);
                Ui.Panel("Only a party", "It did not work. They drank your ale, thanked you and went home. " + town.Name + ": loyalty -2.", "Everybody agrees that it was a lovely evening.");
                Refresh();
            }
            else Trouble.Caught(town, "standing on a barrel and shouting treason", 1.2f, Refresh, On.Town | On.Crowd);
        }

        private static void Change(Settlement place, float loyalty, float security)
        {
            if (place?.Town == null) return;
            place.Town.Loyalty = Math.Max(0f, Math.Min(100f, place.Town.Loyalty + loyalty));
            place.Town.Security = Math.Max(0f, Math.Min(100f, place.Town.Security + security));
        }

        // ---- The countryside ---------------------------------------------------------------------------------

        private static void Hurt(Settlement village, float hearth, int relation)
        {
            if (village?.Village == null) return;
            village.Village.Hearth = Math.Max(10f, village.Village.Hearth - hearth);
            if (relation == 0) return;
            foreach (Hero notable in village.Notables.ToList()) ChangeRelationAction.ApplyPlayerRelation(notable, relation, true, false);
        }

        private class Herd
        {
            public string Id, One, Many, Hint;
            public int Odds, Low, High;
            public Herd(string id, string one, string many, string hint, int odds, int low, int high) { Id = id; One = one; Many = many; Hint = hint; Odds = odds; Low = low; High = high; }
        }

        private void Rustle(int chance)
        {
            Settlement village = Here;
            Scene today = Variety.Open("rustle",
                new Scene("The far pasture is quiet. The only guard is a dog, and it is asleep."),
                new Scene("It is getting misty, and the pasture is a long way from the houses.", 8),
                new Scene("The village has had animals stolen before. There is a new fence, and a bell on the gate.", -8),
                new Scene("The herds have just come down from the hills, and the pasture is full.", 0, 1.35f),
                new Scene("Two farmers are arguing about whose animals these are. They are not looking at the animals.", 6),
                new Scene("Most of the herd has been sold already, and few are left.", 4, 0.75f));
            Herd easy = Any(new Herd("sheep", "sheep", "sheep", "The easiest. They follow anybody who looks confident.", 8, 6, 10), new Herd("hog", "hog", "hogs", "Easy, as long as you bring something to eat.", 5, 4, 7)),
                 fair = new Herd("cow", "cow", "cows", "Worth more, and harder to hide.", 0, 3, 6),
                 hard = Any(new Herd("mule", "mule", "mules", "Useful for carrying your baggage, but loud.", -10, 2, 4), new Herd("sumpter_horse", "sumpter horse", "sumpter horses", "Useful for carrying your baggage, but well guarded.", -11, 2, 4));
            Ui.Ask("The far pasture", today.Told("Animals") + "\n\nWhat do you take?", new[] { easy, fair, hard }.Select(h =>
            {
                int odds = Clamp(chance + today.Odds + h.Odds);
                return new Choice(char.ToUpperInvariant(h.Many[0]) + h.Many.Substring(1) + " (" + odds + "%)", h.Hint, () => GoOn("rustle", village, On.Village | On.Herd, odds, t => Drive(village, t.Chance, h, today.Worth * t.Bonus)));
            }), true, NeverMind("rustle", village));
        }

        private void Drive(Settlement village, int chance, Herd herd, float worth)
        {
            if (Ledger.Roll(chance))
            {
                int head = StreetTools.Some(StreetTools.Between(herd.Low, herd.High) * worth * Math.Max(0.5f, Math.Min(2f, Settings.RewardMultiplier)));
                string got = head + " " + (head == 1 ? herd.One : herd.Many);
                if (StreetTools.GiveItem(herd.Id, head) == "") { int gold = head * 60; L.AddLoot(gold); got = "stolen goods worth " + Ui.Gold(gold); }
                string extra = "";
                if (Lucky)
                {
                    string horse = StreetTools.GiveItem(FineHorse(village), 1);
                    if (horse != "") extra = "A very lucky day: a fine horse came along with them, and it is worth a fortune. Added to your baggage: " + horse + ".";
                }
                Hurt(village, 15f, 0);
                Done("rustle", village, 70f, 2, 8f);
                Ui.Panel("Rustled", "You got away with " + got + ". " + village.Name + " is a little poorer for it.", extra,
                    Ui.One("You walked out as if you owned the place.", "The dog came along for part of the way.", "You closed the gate behind you, so it will take them a while to notice."));
                Refresh();
            }
            else if (Ledger.Roll(45))
            {
                Ledger.Learn(25f);
                L.AddHeat(village, 4f);
                Ui.Panel("Stubborn animals", "You got nothing, but nobody saw you.", Ui.One("The animals sat down, all of them, and would not move.", "They followed you to the gate, and then they went back to eat."));
                Refresh();
            }
            else
            {
                Hurt(village, 0f, -5);
                Trouble.Caught(village, "with somebody else's animals on a rope", 0.7f, Refresh, On.Village | On.Herd);
            }
        }

        private static string FineHorse(Settlement s)
        {
            switch (s.Culture?.StringId)
            {
                case "vlandia": return "noble_horse_western";
                case "battania": return "noble_horse_battania";
                case "sturgia": case "nord": return "noble_horse_northern";
                case "khuzait": return "noble_horse_eastern";
                case "aserai": return "noble_horse_southern";
                default: return "noble_horse_imperial";
            }
        }

        private class Tax
        {
            public string Label, Hint;
            public int Odds, Low, High, Relation;
            public float Hearth;
            public Tax(string label, string hint, int odds, int low, int high, float hearth, int relation) { Label = label; Hint = hint; Odds = odds; Low = low; High = high; Hearth = hearth; Relation = relation; }
        }

        private void TaxMan(int chance)
        {
            Settlement village = Here;
            Scene today = Variety.Open("taxman",
                new Scene("The villagers have gathered at the well to hear what you want."),
                new Scene("They have just sold the harvest, and there is money in every house.", 0, 1.35f),
                new Scene("The last collector was here a month ago, and they are not pleased to see another.", -8),
                new Scene("The headman is away, and nobody else wants to be the one who says no.", 8),
                new Scene("They take you for somebody important and offer you the only chair.", 5, 1.1f),
                new Scene("One of the villagers can read, and stands right in front of you.", -6, 1.1f));
            string easyHint = "They will grumble and pay.", fairHint = "It will hurt, and they will remember it.", hardHint = "Outrageous. The village will suffer for a long time.";
            Tax easy = Any(new Tax("A window tax", easyHint, 10, 300, 600, 10f, -2), new Tax("A chimney tax", easyHint, 10, 300, 600, 10f, -2), new Tax("A tax on dogs", easyHint, 11, 280, 560, 10f, -2)),
                fair = Any(new Tax("A war levy", fairHint, 0, 800, 1400, 30f, -5), new Tax("A new roof for the keep", fairHint, 0, 800, 1400, 30f, -5), new Tax("A toll for a bridge that is not built yet", fairHint, -2, 850, 1500, 30f, -5)),
                hard = Any(new Tax("Ten years of unpaid goose tax", hardHint, -18, 1800, 2800, 60f, -10), new Tax("A tax for complaining about taxes", hardHint, -18, 1800, 2800, 60f, -10), new Tax("Next year's taxes, in advance", hardHint, -17, 1750, 2700, 60f, -10));
            Ui.Ask("In the name of the crown", today.Told() + "\n\n" + (L.Has(Gear.Papers) > 0 ? "You have forged papers with a big seal on them. That helps." : "You have no forged papers. They would help.") + " What do you collect?", new[] { easy, fair, hard }.Select(x =>
            {
                int odds = Clamp(chance + today.Odds + x.Odds);
                return new Choice(x.Label + " (" + odds + "%)", x.Hint, () => GoOn("taxman", village, On.Village | On.Talking, odds, t => Collect(village, t.Chance, x, today.Worth * t.Bonus)));
            }), true, NeverMind("taxman", village));
        }

        private void Collect(Settlement village, int chance, Tax tax, float worth)
        {
            if (Ledger.Roll(chance))
            {
                int gold = Ledger.Reward(StreetTools.Between(tax.Low, tax.High) * worth);
                bool arrears = Lucky;
                if (arrears) gold = (int)(gold * 2.5f);
                Pay(gold);
                bool angry = Ledger.Roll(50);
                Hurt(village, tax.Hearth, angry ? tax.Relation : 0);
                Hero.MainHero.AddSkillXp(DefaultSkills.Charm, 50f);
                Done("con", village, 120f, 4, 9f);
                string papers = Ledger.Roll(35) && L.Use(Gear.Papers) ? "They kept your forged papers for their records. You lost one set." : "";
                Ui.Panel("Paid in full", "They paid. You collected " + Ui.Gold(gold) + ". " + village.Name + " is poorer for it" + (angry ? ", and people here like you less." : "."), papers,
                    arrears ? "A very lucky day: they had been hiding money from the real collector, and they thought you knew." : Ui.One("They paid in small coins, and counted them out loud.", "They said that you were much more polite than the last one."));
                Refresh();
            }
            else if (Ledger.Roll(40))
            {
                Ledger.Learn(40f);
                L.AddHeat(village, 5f);
                Ui.Panel("Nothing to collect", "They did not pay, but they let you go.", Ui.One("The real collector was here on Tuesday, and they have a receipt.", "They voted on it. It was not close."));
                Refresh();
            }
            else
            {
                Hurt(village, 0f, tax.Relation);
                Trouble.Caught(village, "collecting taxes that do not exist", 0.8f, Refresh, On.Village | On.Talking);
            }
        }

        private void Headman(int chance)
        {
            Settlement village = Here;
            Hero headman = village.Notables.FirstOrDefault(h => h.IsHeadman) ?? village.Notables.FirstOrDefault();
            string name = headman?.Name.ToString() ?? "the headman";
            Scene today = Variety.Open("headman",
                new Scene("Everybody is at the well, where " + name + " is giving a speech about drains."),
                new Scene("The whole village is out in the fields, and the door is not even locked.", 8),
                new Scene("The house is full of relatives. They are all asleep after a big meal.", -6, 1.1f),
                new Scene("The village has been saving up for a new mill.", 0, 1.35f),
                new Scene("Two old men are sitting on the bench outside, and they see everything.", -8),
                new Scene("The roof is being mended. Nobody looks twice at one more person with a ladder.", 6, 0.95f));
            int basis = Clamp(chance + today.Odds), chest = Clamp(basis + (L.Has(Gear.Lockpicks) > 0 ? 8 : 0)), desk = Clamp(basis - 6), pantry = Clamp(basis + 18);
            string hiding = Ui.One("The chest under the bed", "The box behind the stove", "The jar on the top shelf");
            On kind = On.Village | On.House;
            Ui.Ask("The headman's house", today.Told() + "\n\nWhere do you look?", new[]
            {
                new Choice(hiding + " (" + chest + "%)", "The village's savings. Lockpicks help.", () => GoOn("headman", village, kind, chest, t => Savings(village, headman, t.Chance, today.Worth * t.Bonus))),
                new Choice("The writing desk (" + desk + "%)", "No money, but there may be a letter about somebody powerful.", () => GoOn("headman", village, kind, desk, t => Desk(village, headman, t.Chance))),
                new Choice("The pantry (" + pantry + "%)", "Food for your men, and a smaller crime.", () => GoOn("headman", village, kind, pantry, t => Pantry(village, headman, t.Chance, t.Bonus)))
            }, true, NeverMind("headman", village));
        }

        private static void Found(Settlement village, Hero headman, float severity)
        {
            if (headman != null && headman.IsAlive) ChangeRelationAction.ApplyPlayerRelation(headman, severity > 0.5f ? -10 : -5);
            Trouble.Caught(village, severity > 0.5f ? Ui.One("under the headman's bed", "in the headman's house, with your arm behind the stove", "climbing out of the headman's window") : "with a whole ham under each arm", severity, Refresh, On.Village | On.House);
        }

        private void Savings(Settlement village, Hero headman, int chance, float worth)
        {
            if (!Ledger.Roll(chance)) { Found(village, headman, 0.8f); return; }
            int goods = Ledger.Reward(StreetTools.Between(500, 1100) * worth);
            string extra = "";
            if (Lucky)
            {
                int find = Ledger.Reward(StreetTools.Between(1500, 2600));
                goods += find;
                extra = "A very lucky day: there was a clay pot full of old gold coins as well, worth " + Ui.Gold(find) + ".";
            }
            L.AddLoot(goods);
            Hurt(village, 25f, 0);
            Done("burgle", village, 110f, 3, 10f);
            Ui.Panel("The village savings", "You got away with stolen goods worth " + Ui.Gold(goods) + ". A fence will buy them. " + village.Name + " is poorer for it.", extra,
                Ui.One("There was a note with them: 'Do not touch.'", "You left the button collection.", "It was the first place you looked."));
            Refresh();
        }

        private void Desk(Settlement village, Hero headman, int chance)
        {
            if (!Ledger.Roll(chance)) { Found(village, headman, 0.8f); return; }
            Hero h = StreetTools.SomeoneWithASecret(village.Village.Bound, headman);
            Done("burgle", village, 110f, 3, 7f);
            if (h != null) L.LearnSecretOf(h);
            else L.Add(Gear.Papers, 1);
            Ui.Panel("The writing desk", h != null ? "You found a letter, and you now know a secret about " + h.Name + ". Talk to them when you want to use it." : "You found no secrets, but you took a stamped letter that will do as forged papers. Forged papers: " + L.Has(Gear.Papers) + ".",
                Ui.One("There was also a long poem about a cow. You left it there.", "You put everything back, a little more tidily than before."));
            Refresh();
        }

        private void Pantry(Settlement village, Hero headman, int chance, float worth)
        {
            if (!Ledger.Roll(chance)) { Found(village, headman, 0.4f); return; }
            var got = new List<string> { StreetTools.GiveItem("cheese", StreetTools.Some(StreetTools.Between(2, 4) * worth)), StreetTools.GiveItem("meat", StreetTools.Some(StreetTools.Between(2, 5) * worth)), StreetTools.GiveItem("butter", StreetTools.Some(StreetTools.Between(1, 3) * worth)) };
            StreetTools.Morale(2f);
            Done("burgle", village, 40f, 1, 4f);
            Ui.Panel("The pantry", "You got away with food: " + string.Join(", ", got.Where(g => g != "")) + ". Party morale: +2.", Ui.One("Your men did not ask where it came from.", "There was a pie on the windowsill. There is no pie on the windowsill now."));
            Refresh();
        }

        // ---- Test scenarios ------------------------------------------------------------------------------------

        public IEnumerable<Scenario> Scenarios()
        {
            yield return Try("Street: pick pockets", true, "pickpocket", 10, Pickpocket);
            yield return Try("Street: burgle a house", true, "burgle", 25, Burgle);
            yield return Try("Street: con a merchant", true, "con", 25, Con);
            yield return Try("Street: spread rumours", true, "rumours", 15, Rumours);
            yield return Try("Street: stir up unrest", true, "unrest", 40, Unrest);
            yield return Try("Village: rustle livestock", false, "rustle", RustleHard, Rustle);
            yield return Try("Village: false tax collector", false, "taxman", TaxHard, TaxMan);
            yield return Try("Village: burgle the headman", false, "headman", HeadmanHard, Headman);
            yield return new Scenario("Complications: show the next one", "A surprise that can happen during a job here. Choose it again and again to see them all.", () =>
            {
                if (Here != null) Variety.Rehearse(Here);
            });
            yield return new Scenario("Get caught: next kind of person", "Choose it again and again to meet them all. An arrest is real!", () =>
            {
                if (Here != null) Trouble.Caught(Here, "with something that is not yours", 0.5f, null, On.Town | On.Village | On.House | On.Market | On.Talking | On.Crowd | On.Herd);
            });
            yield return new Scenario("Street: forget all waiting times here", "Lets you do every street job in this place again at once.", () =>
            {
                foreach (string job in new[] { "pickpocket", "burgle", "con", "rumours", "unrest", "rustle", "taxman", "headman", "gossip" }) L.Drop(Key(job, Here));
                Ui.Log("You can work here again.");
            });
        }

        private static Scenario Try(string title, bool town, string job, int difficulty, Action<int> run)
        {
            return new Scenario(title, town ? "Only in towns. Runs the job at once, whoever owns the place." : "Only in villages. Runs the job at once, whoever owns the place.", () =>
            {
                if (Here == null || (town ? !Here.IsTown : !Here.IsVillage)) { Ui.Log(town ? "This one needs a town." : "This one needs a village."); return; }
                run(L.Chance(Here, difficulty));
            });
        }
    }
}
