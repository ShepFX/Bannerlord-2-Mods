using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace ShepsRoguery
{
    /// <summary>The thieves' den under every town: gear, a fence, somewhere to hide, dice and work.</summary>
    public class DenBehavior : CampaignBehaviorBase, IHasScenarios
    {
        public const string Menu = "sr_den", WaitMenu = "sr_den_wait";
        private const int RoundsADay = 5;
        private readonly ContractsBehavior _contracts;
        private readonly SmugglingBehavior _smuggling;
        private readonly InformantBehavior _informants;

        // The current stretch of waiting. Not saved: a game loaded in the middle of one goes back to the town.
        private float _waitHours, _waited;
        private Action _afterWait;

        public DenBehavior(ContractsBehavior contracts, SmugglingBehavior smuggling, InformantBehavior informants)
        {
            _contracts = contracts;
            _smuggling = smuggling;
            _informants = informants;
        }

        public override void RegisterEvents() { CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus); }
        public override void SyncData(IDataStore store) { }

        private static Settlement Here { get { return Settlement.CurrentSettlement; } }

        // ---- Menus

        private void AddMenus(CampaignGameStarter s)
        {
            s.AddGameMenuOption("town", "sr_den_enter", "{=sr_den_enter}Go down to the thieves' den", args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Submenu;
                return Here != null && Here.IsTown;
            }, args => GameMenu.SwitchToMenu(Menu), false, 3);

            s.AddGameMenu(Menu, "{=!}{SR_DEN_TEXT}", args => Ui.Try("entering the den", () => Enter(args)), GameMenu.MenuOverlayType.SettlementWithBoth);

            Option(s, "work", "Look at the work board", GameMenuOption.LeaveType.Mission, null, () => _contracts.ShowBoard(Here));
            Option(s, "crates", "Smuggling: buy and sell crates", GameMenuOption.LeaveType.Trade, args =>
            {
                int mine = _smuggling.CratesFor(Here);
                args.Tooltip = new TextObject("{=!}" + (mine > 0 ? "You carry " + mine + (mine == 1 ? " crate" : " crates") + " for this den, worth " + Ui.Gold(_smuggling.Due(Here)) + ". " : "")
                    + "Buy crates here and sell them at the den in the town written on them. Guards at town gates may search you, and the more crates you carry, the harder they are to hide.");
                return true;
            }, () => Shop.Open(Here, Refresh, true));
            Option(s, "shop", "Trade: buy tools, sell stolen goods", GameMenuOption.LeaveType.Trade, args =>
            {
                args.Tooltip = new TextObject("{=!}The den pays " + (int)(Shop.Share * 100) + "% of what stolen goods are worth and has " + Ui.Gold(Shop.Purse(Here)) + " to spend. You carry stolen goods worth "
                    + Ui.Gold(Ledger.Current.Loot) + ". Your Roguery, Trade and rank raise the share.");
                return true;
            }, () => Shop.Open(Here, Refresh));
            Option(s, "case", "Case the town", GameMenuOption.LeaveType.SneakIn, args =>
            {
                if (Here.OwnerClan == Clan.PlayerClan) return Off(args, "This is your own town.");
                return !Ledger.Current.Cased(Here) || Off(args, "You know this town inside out for the next " + Ledger.Current.DaysLeft("cased:" + Here.StringId) + " days.");
            }, CaseTown);
            Option(s, "eyes", "Ask about an informant", GameMenuOption.LeaveType.Recruit, args => Here.OwnerClan != Clan.PlayerClan, () => _informants.ShowInformant(Here));
            Option(s, "low", "Do something about the heat", GameMenuOption.LeaveType.Wait, args => Ledger.Current.Heat(Here) >= 1f || Off(args, "Nobody here is looking for you."), CoolDown);
            Option(s, "dice", "Sit down at the dice table", GameMenuOption.LeaveType.Manage, args => !Ledger.Current.Holds("dice:" + Here.StringId) || Off(args, "They remember your dice. Give them "
                + Ledger.Current.DaysLeft("dice:" + Here.StringId) + " more days to forget."), Dice);
            Option(s, "status", "Take stock", GameMenuOption.LeaveType.Leaderboard, null, Status);
            s.AddGameMenuOption(Menu, "sr_den_leave", "{=sr_den_leave}Back up to the streets", args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                return true;
            }, args => GameMenu.SwitchToMenu("town"), true);

            s.AddWaitGameMenu(WaitMenu, "{=!}{SR_WAIT_TEXT}", WaitStarts, args => true, args => Ui.Try("finishing the wait", WaitOver), WaitTick, GameMenu.MenuAndOptionType.WaitMenuShowOnlyProgressOption);
            s.AddGameMenuOption(WaitMenu, "sr_den_wait_stop", "{=sr_den_wait_stop}Give it up", args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Leave;
                return true;
            }, args => { _afterWait = null; StopWaiting(Here != null && Here.IsTown ? Menu : null); }, true);
        }

        private static void Option(CampaignGameStarter s, string id, string text, GameMenuOption.LeaveType icon, Func<MenuCallbackArgs, bool> when, Action then)
        {
            s.AddGameMenuOption(Menu, "sr_den_" + id, "{=sr_den_" + id + "}" + text, args =>
            {
                args.optionLeaveType = icon;
                return Here != null && (when == null || when(args));
            }, args => Ui.Try("doing business in the den", then));
        }

        private static bool Off(MenuCallbackArgs args, string why)
        {
            args.IsEnabled = false;
            args.Tooltip = new TextObject("{=!}" + why);
            return true;
        }

        private void Enter(MenuCallbackArgs args)
        {
            args.MenuTitle = new TextObject("{=sr_den_title}The Thieves' Den");
            if (Here == null) return;
            Background(args);
            Describe();
        }

        private static void Background(MenuCallbackArgs args)
        {
            args.MenuContext.SetBackgroundMeshName(Here.SettlementComponent.WaitMeshName);
            args.MenuContext.SetAmbientSound("event:/map/ambient/node/settlements/2d/tavern");
        }

        private static void Describe()
        {
            if (Here == null) return;
            Ledger l = Ledger.Current;
            Ui.Set("SR_DEN_TEXT", Place(Here.Culture?.StringId) + " " + Welcome(l.Rank) + (Here.OwnerClan == Clan.PlayerClan ? " Nobody mentions that the town is yours. Everybody has noticed." : "")
                + "\n\nUp in the streets, the watch is " + Rules.HeatWord(l.Heat(Here)) + ".");
        }

        private static void Refresh()
        {
            Describe();
            if (Campaign.Current.CurrentMenuContext != null) Campaign.Current.GameMenuManager.RefreshMenuOptions(Campaign.Current.CurrentMenuContext);
        }

        private static string Place(string culture)
        {
            switch (culture)
            {
                case "empire": return "The old bathhouse has been dry for a century, but the cellars under it are full. Someone has hung a wanted poster on every pillar and given each of them a moustache.";
                case "vlandia": return "Behind the third barrel in the wine cellar there is a door, and behind the door there is a better wine cellar.";
                case "battania": return "The den is a hollow under the roots of an oak that was here before the town. The fire is small, the stories are long, and the knives are very sharp.";
                case "sturgia": case "nord": return "An upturned longship makes the roof. It smells of tar, wet fur and other people's silver.";
                case "aserai": return "Past the carpet seller, under the carpet, down the steps. Tea is served before business, and business is served before dawn.";
                case "khuzait": return "A felt tent stands inside a burnt-out stable, so that nobody sees either. The horses outside have had their brands changed.";
                default: return "The way down is through a tannery, which keeps the curious out.";
            }
        }

        private static string Welcome(int rank)
        {
            switch (rank)
            {
                case 0: return "A dozen people stop talking when you come in. They do not know you.";
                case 1: return "Somebody nods at you, and somebody else checks their purse.";
                case 2: return "They keep a stool for you now. It wobbles, but it is yours.";
                case 3: return "The good ale comes out without your asking for it.";
                case 4: return "Nobody saw you come in. They are rather proud of you for that.";
                case 5: return "The young ones stare. One of them asks whether the story about the bell tower is true.";
                default: return "They stand up when you come in. You wish that they would not, and you would mind if they stopped.";
            }
        }

        // ---- Heat and scouting

        private void CoolDown()
        {
            Ledger l = Ledger.Current;
            Settlement town = Here;
            float heat = l.Heat(town);
            int bribe = (int)(200 + heat * 35);
            Ui.Ask("The heat", "The watch in " + town.Name + " is " + Rules.HeatWord(heat) + " (" + (int)Math.Ceiling(heat) + " of 100). It passes on its own, slowly, or faster with help.", new[]
            {
                new Choice("Lie low here for 8 hours (" + Ui.Gold(100) + ")", "A cot, a bowl of soup, and no windows. Heat: -10.", () => Hide(town, 8f, 100, 10f), OwnTime && Hero.MainHero.Gold >= 100),
                new Choice("Lie low here for a day (" + Ui.Gold(250) + ")", "A real bed this time. Heat: -30.", () => Hide(town, 24f, 250, 30f), OwnTime && Hero.MainHero.Gold >= 250),
                new Choice("Pay the captain of the watch (" + Ui.Gold(bribe) + ")", "At once. Heat: -40.", () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, bribe);
                    l.AddHeat(town, -40f);
                    Ledger.Learn(40f);
                    Ui.Panel("The captain takes your money", "You paid " + Ui.Gold(bribe) + ". The watch in " + town.Name + " is now " + Rules.HeatWord(l.Heat(town)) + ". Heat: " + (int)Math.Ceiling(l.Heat(town)) + " of 100.",
                        Ui.One("The captain says that your description could fit almost anybody.", "The posters with your face on them come down. They were a poor likeness anyway."));
                    Refresh();
                }, Hero.MainHero.Gold >= bribe)
            });
        }

        private void Hide(Settlement town, float hours, int price, float cooled)
        {
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, price);
            StartWaiting(hours, "You hide in the den under " + town.Name + " while the watch looks for you up in the streets.", () =>
            {
                Ledger.Current.AddHeat(town, -cooled);
                Ui.Panel("Things have calmed down", "You stayed hidden. The watch in " + town.Name + " is now " + Rules.HeatWord(Ledger.Current.Heat(town)) + ". Heat: " + (int)Math.Ceiling(Ledger.Current.Heat(town)) + " of 100.",
                    Ui.One("They have arrested somebody else for it. You feel almost sorry for him.", ""));
            });
        }

        private void CaseTown()
        {
            Settlement town = Here;
            int price = 300;
            Action done = () => { Ledger.Current.Case(town, 14); };
            Ui.Ask("Casing " + town.Name, "Who guards what, and when are they asleep? Knowing makes every job here easier for two weeks.", new[]
            {
                new Choice("Do it yourself (6 hours)", OwnTime ? "Costs only time, and teaches you something." : "Your army commander has other plans for your day.", () => StartWaiting(6f, "You walk around " + town.Name + " all day, buying apples and watching the guards.", () =>
                {
                    done();
                    Ledger.Learn(80f);
                    Ledger.Current.AddHeat(town, 2f);
                    Ui.Panel(town.Name + " is cased", "You know who guards what and when they sleep. Every job in " + town.Name + " is easier for 14 days. Your Roguery improves.");
                }), OwnTime),
                new Choice("Send the children (" + Ui.Gold(price) + ")", "Nobody looks at children.", () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, price);
                    done();
                    Ui.Panel(town.Name + " is cased", "You paid the children " + Ui.Gold(price) + " and they told you everything. Every job in " + town.Name + " is easier for 14 days.", "They also know what the captain had for breakfast, and who with.");
                    Refresh();
                }, Hero.MainHero.Gold >= price)
            });
        }

        // ---- Waiting

        private void StartWaiting(float hours, string text, Action after)
        {
            _waitHours = hours;
            _waited = 0f;
            _afterWait = after;
            Ui.Set("SR_WAIT_TEXT", text);
            GameMenu.SwitchToMenu(WaitMenu);
        }

        private void WaitStarts(MenuCallbackArgs args)
        {
            args.MenuTitle = new TextObject("{=sr_den_title}The Thieves' Den");
            if (Here != null) Background(args);
            if (PlayerEncounter.Current != null) PlayerEncounter.Current.IsPlayerWaiting = true;
            args.MenuContext.GameMenu.SetTargetedWaitingTimeAndInitialProgress(Math.Max(1f, _waitHours), 0f);
        }

        private void WaitTick(MenuCallbackArgs args, CampaignTime dt)
        {
            if (_afterWait == null) { StopWaiting(Here != null && Here.IsTown ? "town" : null); return; }
            // A siege or an army may have other plans for the player.
            string due = Campaign.Current.Models.EncounterGameMenuModel.GetGenericStateMenu();
            if (due != "town_wait_menus")
            {
                _afterWait = null;
                StopWaiting(due);
                return;
            }
            _waited += (float)dt.ToHours;
            args.MenuContext.GameMenu.SetProgressOfWaitingInMenu(Math.Min(1f, _waited / Math.Max(1f, _waitHours)));
        }

        private void WaitOver()
        {
            Action after = _afterWait;
            _afterWait = null;
            StopWaiting(Menu);
            after?.Invoke();
            if (Here != null) Refresh();
        }

        private static void StopWaiting(string menu)
        {
            if (Campaign.Current.CurrentMenuContext?.GameMenu != null && Campaign.Current.CurrentMenuContext.GameMenu.IsWaitActive) Campaign.Current.CurrentMenuContext.GameMenu.EndWait();
            if (PlayerEncounter.Current != null && (menu == Menu || menu == "town")) PlayerEncounter.Current.IsPlayerWaiting = false;
            if (string.IsNullOrEmpty(menu)) GameMenu.ExitToLast();
            else GameMenu.SwitchToMenu(menu);
        }

        // ---- Dice

        /// <summary>Rounds played today. Kept in the ledger, so loading a save does not reopen the table.</summary>
        private static int Rounds { get { return Ledger.Current.Held("diceround:").Count(); } }

        /// <summary>Time in somebody else's army is not the player's own to spend.</summary>
        private static bool OwnTime { get { return MobileParty.MainParty.Army == null || MobileParty.MainParty.Army.LeaderParty == MobileParty.MainParty; } }

        private void Dice()
        {
            Settlement town = Here;
            if (Rounds >= RoundsADay)
            {
                Ui.Panel("No more dice today", "You have played your " + RoundsADay + " rounds for today. Come back tomorrow.");
                return;
            }
            int most = 200 * (int)Math.Pow(2, Math.Min(4, Ledger.Current.Rank + 1));
            Ui.Ask("Dice", Ui.One("Highest throw takes the pot. The house throws second, and smiles.", "Two dice, one pot, and a great many people standing behind you.") + "\n\nYou have " + Ui.Gold(Hero.MainHero.Gold) + ". Rounds left today: " + (RoundsADay - Rounds) + ".",
                new[] { most / 8, most / 2, most }.Select(bet => new Choice("Bet " + Ui.Gold(bet), "They let you bet more as your name grows.", () => Throw(town, bet), Hero.MainHero.Gold >= bet)), true, Refresh);
        }

        private void Throw(Settlement town, int bet)
        {
            int cheat = Math.Max(20, Math.Min(75, 50 + Ledger.Roguery / 7)), seen = Math.Max(5, 30 - Ledger.Roguery / 12 - Ledger.Current.Rank);
            Ui.Ask("The pot is " + Ui.Gold(bet * 2), "You throw one pair of dice against the house. You also have a loaded pair of your own in your sleeve.", new[]
            {
                new Choice("Throw honestly (47%)", "The house always keeps a little for itself.", () => Settle(bet, Ledger.Roll(47), Ui.One("Six and five! The house stops smiling.", "Double five. Somebody whistles."), Ui.One("Two and one. Somebody pats you on the back. It does not help.", "Two ones. It does not get worse than that."))),
                new Choice("Use your own dice (" + cheat + "%)", "Roguery. There is a " + seen + "% chance that somebody notices.", () =>
                {
                    if (Ledger.Roll(seen))
                    {
                        GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, bet);
                        Hero.MainHero.HitPoints = Math.Max(1, Hero.MainHero.HitPoints - 15);
                        Ledger.Current.Hold("dice:" + town.StringId, 7);
                        Ui.Panel("Caught cheating", "They saw you swap the dice. You lose " + Ui.Gold(bet) + ", take a beating (-15 health) and cannot play here for 7 days. Standing: -2.",
                            "There were three dice on the table. There should have been two.");
                        Ledger.Current.AddStanding(-2);
                        Refresh();
                        return;
                    }
                    Ledger.Learn(25f);
                    Settle(bet, Ledger.Roll(cheat), "Six and six. You look as surprised as you can.", "Even with your own dice, the house threw higher.");
                })
            }, false);
        }

        private void Settle(int bet, bool won, string good, string bad)
        {
            Ledger.Current.Hold("diceround:" + (Rounds + 1), 0);
            Ledger.Current.Count(won ? "dice_won" : "dice_lost");
            if (won) GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, bet);
            else GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, bet);
            Ui.Panel(won ? "You win " + Ui.Gold(bet) : "You lose " + Ui.Gold(bet), Dice, won ? good : bad);
        }

        // ---- Taking stock

        private void Status()
        {
            Ledger l = Ledger.Current;
            int next = Rules.NextRankAt(l.Standing);
            string secrets = string.Join(", ", l.Held("secret:").Select(Hero.Find).Where(h => h != null && h.IsAlive).Select(h => h.Name.ToString()));
            string hot = string.Join(", ", l.HotPlaces.Select(s => s.Name + " (" + (int)l.Heat(s) + ")"));
            Ui.Panel(Hero.MainHero.Name + ", " + l.RankName,
                "Standing: " + l.Standing + (next > 0 ? " (next rank at " + next + ")" : "") + ". Roguery: " + Ledger.Roguery + ".",
                "Tools: " + string.Join(", ", new[] { Gear.Lockpicks, Gear.Rope, Gear.Papers, Gear.Poison }.Select(g => Rules.NameOf(g) + " " + l.Has(g))) + ".\nStolen goods: " + (l.Loot == 0 ? "none." : l.LootList() + ". Honest worth: " + Ui.Gold(l.Loot) + "."),
                "Heat here: " + (int)Math.Ceiling(l.Heat(Here)) + " of 100." + (hot == "" ? "" : "\nLooking for you: " + hot + "."),
                secrets == "" ? "You know nobody's secrets." : "You know something about: " + secrets + ".",
                _contracts.Status(), _smuggling.Status(), _informants.Status(),
                "Contracts filled: " + l.Tally("contracts") + ". Times caught: " + l.Tally("caught") + ". Times jailed: " + l.Tally("jailed") + ".");
        }

        // ---- Trying it out

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("Next rank", "Gives you enough standing for the next rank. Changes the den, the prices and the work on offer.", () =>
            {
                int next = Rules.NextRankAt(Ledger.Current.Standing);
                if (next > 0) Ledger.Current.AddStanding(next - Ledger.Current.Standing);
                else Ui.Log("You are already at the top.");
            });
            yield return new Scenario("Full pockets", "10 of every tool, stolen goods worth 5,000 denars and 10,000 denars in gold.", () =>
            {
                foreach (Gear g in Enum.GetValues(typeof(Gear))) Ledger.Current.Add(g, 10);
                Ledger.Current.AddLoot(5000);
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 10000);
            });
            yield return new Scenario("The whole town is looking for you", "Sets the heat here to 80, so you can try lying low and bribing the watch.", () =>
            {
                if (Here == null) return;
                float missing = 80f - Ledger.Current.Heat(Here);
                if (missing > 0f && Settings.HeatPerJob > 0f) Ledger.Current.AddHeat(Here, missing / Settings.HeatPerJob);
                Ui.Log("Heat in " + Here.Name + ": " + (int)Ledger.Current.Heat(Here) + ".");
            });
            yield return new Scenario("Go to the den", "Towns only.", () =>
            {
                if (Here != null && Here.IsTown) GameMenu.SwitchToMenu(Menu);
                else Ui.Log("Try this one in a town.");
            });
        }
    }
}
