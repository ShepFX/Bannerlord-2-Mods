using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;

namespace ShepsRoguery
{
    /// <summary>One kind of crate: where it came from, where it is wanted, and for how much. The crates themselves are items.</summary>
    public class Cargo
    {
        public int Slot, Cost, Pays, LastDay;
        public bool Taken = true;                                // false while it is only on offer in a den
        public string FromId = "", ToId = "";

        public Settlement To { get { return Settlement.Find(ToId); } }
        public bool Late { get { return Ledger.Today > LastDay; } }
        public string ItemId { get { return SmugglingBehavior.ItemIdOf(Slot); } }

        public string Write() { return string.Join("|", "c", Slot, FromId, ToId, Cost, Pays, LastDay); }

        public static Cargo Read(string line)
        {
            string[] p = (line ?? "").Split('|');
            if (p.Length < 7 || p[0] != "c" || !int.TryParse(p[1], out int slot) || slot < 1 || slot > SmugglingBehavior.Slots || !int.TryParse(p[4], out int cost)
                || !int.TryParse(p[5], out int pays) || !int.TryParse(p[6], out int day)) return null;
            return new Cargo { Slot = slot, FromId = p[2], ToId = p[3], Cost = cost, Pays = pays, LastDay = day };
        }
    }

    /// <summary>Crates bought in one den and sold in another, past every gate on the way. The trading itself is done by Shop.</summary>
    public class SmugglingBehavior : CampaignBehaviorBase, IHasScenarios
    {
        public const int Slots = 16;
        private const int StockDays = 4;
        private const string ItemPrefix = "sr_crate_";

        public static SmugglingBehavior Current { get; private set; }

        private readonly ContractsBehavior _contracts;
        private List<Cargo> _cargo = new List<Cargo>();
        private List<string> _old = new List<string>();          // runs from a save of version 0.2.0 or earlier
        private bool _checkDue;

        public SmugglingBehavior(ContractsBehavior contracts) { _contracts = contracts; Current = this; }

        public static string ItemIdOf(int slot) { return ItemPrefix + slot; }
        private static ItemRoster Baggage { get { return Campaign.Current?.MainParty?.ItemRoster; } }
        private static ItemObject Item(string id) { return MBObjectManager.Instance?.GetObject<ItemObject>(id); }

        private static int Carried(Cargo c)
        {
            ItemObject item = Baggage == null ? null : Item(c.ItemId);
            return item == null ? 0 : Baggage.GetItemNumber(item);
        }

        /// <summary>How many crates the player has on him.</summary>
        public int Crates { get { return _cargo.Sum(Carried); } }
        public int CratesFor(Settlement town) { return _cargo.Where(c => c.ToId == town.StringId).Sum(Carried); }

        /// <summary>What the player's crates bring in this town. The buyers have the money ready.</summary>
        public int Due(Settlement town) { return _cargo.Where(c => c.ToId == town.StringId).Sum(c => Carried(c) * PriceOf(c, town, true)); }

        public override void RegisterEvents()
        {
            CampaignEvents.SettlementEntered.AddNonSerializedListener(this, OnEntered);
            CampaignEvents.AfterGameMenuInitializedEvent.AddNonSerializedListener(this, OnMenu);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () => Ui.Try("checking the crates", Daily));
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => Ui.Try("labelling the crates", () => { Convert(); Label(); }));
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = _cargo.Select(c => c.Write()).Concat(_old).ToList();
            store.SyncData("sr_runs", ref lines);
            if (!store.IsLoading) return;
            lines = lines ?? new List<string>();
            _cargo = lines.Select(Cargo.Read).Where(c => c != null).GroupBy(c => c.Slot).Select(g => g.First()).ToList();
            _old = lines.Where(l => l != null && !l.StartsWith("c|")).ToList();
        }

        /// <summary>Deliveries from an older version become crates in the baggage.</summary>
        private void Convert()
        {
            foreach (string line in _old)
            {
                string[] p = line.Split('|');
                if (p.Length < 5 || !int.TryParse(p[2], out int crates) || !int.TryParse(p[3], out int pay) || !int.TryParse(p[4], out int day) || crates < 1 || Settlement.Find(p[1]) == null) continue;
                Give(p[0], p[1], crates, pay / crates / 3, pay / crates, day);
            }
            _old.Clear();
        }

        private int FreeSlot(IEnumerable<Cargo> alsoTaken = null)
        {
            var taken = new HashSet<int>(_cargo.Concat(alsoTaken ?? new Cargo[0]).Select(c => c.Slot));
            return Enumerable.Range(1, Slots).FirstOrDefault(i => !taken.Contains(i));
        }

        private void Give(string from, string to, int crates, int cost, int pays, int lastDay)
        {
            Tidy();
            int slot = FreeSlot();
            ItemObject item = slot == 0 || Baggage == null ? null : Item(ItemIdOf(slot));
            if (item == null) return;
            _cargo.Add(new Cargo { Slot = slot, FromId = from, ToId = to, Cost = cost, Pays = pays, LastDay = lastDay });
            Baggage.AddToCounts(item, crates);
        }

        /// <summary>
        /// Forgets kinds of crates that are gone and past their day. Until then they may only be out of the baggage for a while,
        /// in a stash for example, unless the labels are needed for others.
        /// </summary>
        private void Tidy()
        {
            _cargo.RemoveAll(c => Carried(c) == 0 && c.Late);
            if (_cargo.Count > Slots - 6) _cargo.RemoveAll(c => Carried(c) == 0);
        }

        /// <summary>
        /// Writes on every crate where it goes, what it brings and how long it has. The game does not save the names of items,
        /// and the days run down, so this is done again whenever a campaign starts and every day.
        /// </summary>
        private void Label()
        {
            for (int slot = 1; slot <= Slots; slot++)
            {
                Cargo c = _cargo.FirstOrDefault(x => x.Slot == slot);
                int days = c == null ? 0 : c.LastDay - Ledger.Today;
                string name = c?.To == null ? "Smuggled crate" : Roads.Clean(c.To.Name.ToString()) + " crate (" + (c.Late ? "late, pays " + c.Cost : "pays " + c.Pays + ", " + (days < 1 ? "today" : days == 1 ? "1 day" : days + " days")) + ")";
                ItemObject item = Item(ItemIdOf(slot));
                if (item != null) typeof(ItemObject).GetProperty("Name").SetValue(item, new TextObject("{=!}" + name));
            }
        }

        public string Status()
        {
            List<Cargo> mine = _cargo.Where(c => Carried(c) > 0).ToList();
            return mine.Count == 0 ? "" : "Crates in your baggage:\n" + string.Join("\n", mine.Select(c => "- " + Carried(c) + " x " + Item(c.ItemId)?.Name));
        }

        // ---- Trading, called by Shop

        /// <summary>What a crate costs or brings here, or -1 if this is not a crate.</summary>
        public int PriceOf(string itemId, Settlement town, bool playerSells)
        {
            if (!itemId.StartsWith(ItemPrefix)) return -1;
            Cargo c = _cargo.FirstOrDefault(x => x.ItemId == itemId);
            return c == null ? 1 : PriceOf(c, town, playerSells);
        }

        private static int PriceOf(Cargo c, Settlement town, bool playerSells)
        {
            int brings = c.ToId != town.StringId ? c.Cost / 2 : c.Late ? c.Cost : c.Pays;
            if (playerSells) return Math.Max(1, brings);
            return c.FromId == town.StringId && c.ToId != town.StringId ? Math.Max(2, c.Cost) : Math.Max(c.Cost, brings) + 10;   // never cheaper than what the den pays for it
        }

        private static string StockKey(Cargo c) { return "crates:" + c.FromId + ":" + c.ToId; }

        /// <summary>Puts crates on the den's table: some for nearby towns, some for far ones, and some for towns the player has a contract in.</summary>
        public void Lay(Settlement town, ItemRoster table)
        {
            Tidy();
            Ledger l = Ledger.Current;
            List<KeyValuePair<Settlement, float>> reachable = Town.AllTowns.Select(t => t.Settlement).Where(s => s != town && !s.IsUnderSiege)
                .Select(s => new KeyValuePair<Settlement, float>(s, Roads.Steps(town, s))).Where(p => p.Value < 50f).OrderBy(p => p.Value).ToList();
            List<Settlement> wanted = _contracts.Active.Where(c => c.Job == "smuggle").Select(c => c.Place).Where(s => s != null && s != town).ToList();
            foreach (Settlement to in wanted.Union(new[] { 0, 1, 4, 7, 13 }.Where(i => i < reachable.Count).Select(i => reachable[i].Key)))
            {
                float steps = Roads.Steps(town, to);
                if (steps >= 50f) continue;
                int profit = Ledger.Reward(110f + 95f * Math.Min(12f, steps)), cost = Math.Max(20, profit / 20 * 10), last = Ledger.Today + Roads.Days(steps);
                Cargo kind = _cargo.FirstOrDefault(c => c.FromId == town.StringId && c.ToId == to.StringId && c.Cost == cost && c.Pays == cost + profit && c.LastDay == last);
                if (kind == null)
                {
                    int slot = FreeSlot();
                    if (slot == 0) break;                        // sixteen kinds of crates in the baggage: enough
                    kind = new Cargo { Slot = slot, FromId = town.StringId, ToId = to.StringId, Cost = cost, Pays = cost + profit, LastDay = last, Taken = false };
                    _cargo.Add(kind);
                }
                if (!l.Holds(StockKey(kind)))
                {
                    l.Hold(StockKey(kind), StockDays - 1);
                    l.Note(StockKey(kind), 4 + l.Rank * 2);
                }
                int n = l.Tally(StockKey(kind));
                ItemObject item = Item(kind.ItemId);
                if (item != null && n > 0) table.AddToCounts(item, n);
            }
            Label();
        }

        /// <summary>What the player has of every kind, to compare with afterwards.</summary>
        public Dictionary<string, int> Count() { return _cargo.ToDictionary(c => c.ItemId, Carried); }

        /// <summary>The trade screen has closed.</summary>
        public void Traded(Settlement town, Dictionary<string, int> before)
        {
            int delivered = 0, inTime = 0, bought = 0, earned = 0;
            var finished = new List<Cargo>();                    // sold out, or offered and not bought
            foreach (Cargo c in _cargo)
            {
                before.TryGetValue(c.ItemId, out int had);
                int gone = had - Carried(c);
                if (gone >= 0 && Carried(c) == 0 && (gone > 0 || c.FromId == town.StringId && !c.Taken)) finished.Add(c);
                if (gone < 0) c.Taken = true;
                if (gone < 0)
                {
                    bought -= gone;
                    if (c.FromId == town.StringId) Ledger.Current.Note(StockKey(c), Math.Max(0, Ledger.Current.Tally(StockKey(c)) + gone));
                }
                else if (gone > 0 && c.ToId == town.StringId)
                {
                    delivered += gone;
                    earned += gone * PriceOf(c, town, true);
                    if (!c.Late) inTime += gone;
                }
            }
            _cargo.RemoveAll(finished.Contains);
            Label();
            if (delivered > 0)
            {
                Ledger l = Ledger.Current;
                int total = l.Tally("crates"), standing = (total + inTime) / 2 - total / 2;
                l.Note("crates", total + inTime);                // counted over all deliveries, so selling one at a time gains nothing
                Ledger.Learn(25f * inTime + 5f * (delivered - inTime));
                Ui.Panel("Crates delivered", "You handed over " + Say(delivered) + " and were paid " + Ui.Gold(earned) + "." + (standing > 0 ? " Standing: +" + standing + "." : ""),
                    Ui.One("Nobody tells you what was in them, and you know better than to ask.", ""));
                if (standing > 0) l.AddStanding(standing);
                if (inTime >= 2) News.Report("smuggle", town);
            }
            if (bought > 0) Ui.Log("Loaded " + Say(bought) + ". Every crate says where it goes and when. Guards may search you at any town gate.");
        }

        private static string Say(int crates) { return crates + (crates == 1 ? " crate" : " crates"); }

        // ---- The gates

        private void OnEntered(MobileParty party, Settlement settlement, Hero hero)
        {
            if (party == null || party != MobileParty.MainParty) return;
            _checkDue = Crates > 0 && settlement.IsTown && settlement.OwnerClan != Clan.PlayerClan && Ledger.Roll(45 + (int)(Ledger.Current.Heat(settlement) / 2f));
        }

        /// <summary>Waits for the town menu, because the player is only halfway through the gate when the game says they have entered.</summary>
        private void OnMenu(MenuCallbackArgs args)
        {
            if (!_checkDue || args?.MenuContext?.GameMenu == null || args.MenuContext.GameMenu.StringId != "town") return;
            _checkDue = false;
            if (Settlement.CurrentSettlement != null && Crates > 0) Ui.Try("searching the baggage", () => GateCheck(Settlement.CurrentSettlement));
        }

        private static int HideChance(Settlement town, int crates) { return Ledger.Current.Chance(town, 5 + crates * 2); }

        private void GateCheck(Settlement town)
        {
            Ledger l = Ledger.Current;
            int crates = Crates, hide = HideChance(town, crates), bribe = 150 + crates * 60 + (int)(l.Heat(town) * 10f);
            Ui.Ask("A search at the gate", "The guards want to search your baggage. You are carrying " + crates + " smuggled " + (crates == 1 ? "crate" : "crates") + ". If they find them, you lose them and are caught.", new[]
            {
                new Choice("Trust your hiding place (" + hide + "%)", "Roguery, your rank and how alert " + town.Name + " is.", () =>
                {
                    if (Ledger.Roll(hide)) Passed(Ui.One("The sergeant searched the wrong wagon and let you go.", "He poked the sacks with a spear and missed a crate by the width of a finger."), 40f);
                    else Seized(town);
                }),
                l.Has(Gear.Papers) > 0 ? new Choice("Show forged papers (95%)", "Uses up one set.", () =>
                {
                    l.Use(Gear.Papers);
                    if (Ledger.Roll(95)) Passed("According to your forged papers the crates belong to his captain, so he did not look inside. One set of papers is gone.", 25f);
                    else Seized(town);
                }) : null,
                new Choice("Buy him a drink (" + Ui.Gold(bribe) + ")", "Always works.", () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, bribe);
                    Passed("You paid " + Ui.Gold(bribe) + " and the sergeant looked the other way.", 10f);
                }, Hero.MainHero.Gold >= bribe),
                new Choice("Turn around", "Leave " + town.Name + " and try again another time.", () =>
                {
                    l.AddHeat(town, 4f);
                    if (Settlement.CurrentSettlement == null) return;
                    PlayerEncounter.LeaveSettlement();
                    if (PlayerEncounter.Current != null) PlayerEncounter.Finish();
                })
            }, false);
        }

        private static void Passed(string how, float xp)
        {
            Ledger.Learn(xp);
            Ui.Panel("Through the gate", "Your crates are safe and you are inside. " + how);
        }

        private void Seized(Settlement town)
        {
            int crates = Crates;
            foreach (Cargo c in _cargo)
            {
                int n = Carried(c);
                if (n > 0) Baggage.AddToCounts(Item(c.ItemId), -n);
            }
            _cargo.Clear();
            Ledger.Current.AddStanding(-4);
            Trouble.Caught(town, "with " + Say(crates) + " that nobody has paid duty on. The crates are gone, and so is what you paid for them", 1f);
        }

        private void Daily()
        {
            Tidy();
            foreach (Cargo c in _cargo)
            {
                if (c.To == null) continue;
                if (c.LastDay - Ledger.Today == 1) Ui.Log("Tomorrow is the last day to deliver " + Say(Carried(c)) + " to " + c.To.Name + " at the full price.");
                else if (Ledger.Today == c.LastDay + 1) Ui.Log("Too late for the crates for " + c.To.Name + ". The den there now pays only " + Ui.Gold(c.Cost) + " each.");
            }
            Label();
        }

        // ---- Trying it out

        private void Test(Settlement town)
        {
            Settlement from = Town.AllTowns.Select(t => t.Settlement).First(s => s != town);
            Give(from.StringId, town.StringId, 4, 100, 300, Ledger.Today + 5);
            Label();
        }

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("Crates for this town", "Puts 4 crates in your baggage that you can sell at the den here.", () =>
            {
                Settlement town = ContractsBehavior.NearestTown();
                if (town == null) return;
                Test(town);
                Ui.Log("4 crates loaded. Sell them at the thieves' den in " + town.Name + ".");
            });
            yield return new Scenario("Gate search now", "Towns only. A guard searches your baggage, with 4 crates in it.", () =>
            {
                Settlement town = Settlement.CurrentSettlement;
                if (town == null || !town.IsTown) { Ui.Log("Try this one in a town."); return; }
                if (Crates == 0) Test(town);
                GateCheck(town);
            });
        }
    }
}
