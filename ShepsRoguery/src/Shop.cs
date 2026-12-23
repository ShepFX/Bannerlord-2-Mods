using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Inventory;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace ShepsRoguery
{
    /// <summary>The den's shop, fence and smugglers, on the game's own trade screen.</summary>
    public static class Shop
    {
        public const int RestockDays = 4;
        private const float BuyBack = 0.35f;            // what the den pays for tools, as a share of the full price
        private static readonly Gear[] Everything = { Gear.Lockpicks, Gear.Rope, Gear.Papers, Gear.Poison };
        private static InventoryLogic _opened;

        // ---- Prices. The den must never pay as much for a thing as it asks for it, or the player could get rich standing still.

        /// <summary>What the player pays for a tool.</summary>
        public static int Asks(Gear g, int rank) { return (int)(Rules.Price(g) * (1f - rank * 0.04f)); }

        /// <summary>What the player gets for a tool.</summary>
        public static int Pays(Gear g) { return (int)(Rules.Price(g) * BuyBack); }

        /// <summary>The share of their honest worth that stolen goods bring here and now.</summary>
        public static float Share { get { return Rules.FencePays(Ledger.Roguery, Hero.MainHero.GetSkillValue(DefaultSkills.Trade), Ledger.Current.Rank); } }

        private class DenPrices : IMarketData
        {
            private readonly Settlement _town;
            private readonly float _share = Share;
            private readonly int _rank = Ledger.Current.Rank;
            public DenPrices(Settlement town) { _town = town; }

            public int GetPrice(ItemObject item, MobileParty tradingParty, bool isSelling, PartyBase merchantParty) { return GetPrice(new EquipmentElement(item), tradingParty, isSelling, merchantParty); }

            public int GetPrice(EquipmentElement element, MobileParty tradingParty, bool isSelling, PartyBase merchantParty)
            {
                string id = element.Item.StringId;
                int crate = SmugglingBehavior.Current.PriceOf(id, _town, isSelling);
                if (crate >= 0) return crate;
                int worth = Ledger.WorthOf(id);
                if (worth > 0) return isSelling ? Math.Max(1, (int)(worth * _share)) : worth;
                foreach (Gear g in Everything) if (Ledger.ItemOf(g) == id) return isSelling ? Pays(g) : Asks(g, _rank);
                // Anything honest: half of what the market upstairs would do for it.
                int price = _town.Town.MarketData.GetPrice(element, tradingParty, isSelling, merchantParty);
                return isSelling ? price / 2 : price * 2;
            }
        }

        // ---- What is on the table

        private static string PurseKey(Settlement town) { return "purse:" + town.StringId; }
        private static string StockKey(Settlement town, Gear g) { return "stock:" + town.StringId + ":" + g; }

        /// <summary>What the den has left to spend.</summary>
        public static int Purse(Settlement town) { Restock(town); return Ledger.Current.Tally(PurseKey(town)); }

        private static void Restock(Settlement town)
        {
            Ledger l = Ledger.Current;
            string key = "restock:" + town.StringId;
            if (l.Holds(key)) return;
            l.Hold(key, RestockDays - 1);
            l.Note(PurseKey(town), 4000 + l.Rank * 2500 + MBRandom.RandomInt(1500));
            foreach (Gear g in Everything) l.Note(StockKey(town, g), Usual(g, l.Rank) + MBRandom.RandomInt(3));
        }

        private static int Usual(Gear g, int rank)
        {
            switch (g)
            {
                case Gear.Lockpicks: return 8 + rank;
                case Gear.Rope: return 3 + rank / 2;
                case Gear.Papers: return 2 + rank / 2;
                default: return 1 + rank / 2;
            }
        }

        private class DenPurse : InventoryListener
        {
            private readonly Settlement _town;
            private readonly int _forCrates;                     // the buyers of the player's crates bring their own money
            public DenPurse(Settlement town) { _town = town; _forCrates = SmugglingBehavior.Current.Due(town); }
            public override int GetGold() { return Ledger.Current.Tally(PurseKey(_town)) + _forCrates; }
            public override void SetGold(int gold) { Ledger.Current.Note(PurseKey(_town), Math.Max(0, gold - SmugglingBehavior.Current.Due(_town))); }
            public override TextObject GetTraderName() { return NameOf(_town); }
            public override PartyBase GetOppositeParty() { return _town.Party; }
            public override void OnTransaction() { }
        }

        private static TextObject NameOf(Settlement town) { return new TextObject("{=!}The den under " + town.Name); }

        // ---- The screen

        /// <summary>Opens the trade screen. Built like InventoryScreenHelper.OpenScreenAsTrade, with the den's own goods, prices and purse.</summary>
        /// <param name="crates">Whether crates are on the table instead of tools. The player can sell anything either way.</param>
        public static void Open(Settlement town, Action closed, bool crates = false)
        {
            Restock(town);
            Ledger l = Ledger.Current;
            var table = new ItemRoster();
            if (crates) SmugglingBehavior.Current.Lay(town, table);
            else foreach (Gear g in Everything)
            {
                ItemObject item = Ledger.Item(Ledger.ItemOf(g));
                if (item == null) { Ui.Log("The den's goods are missing. Is ModuleData/sr_items.xml still in the mod's folder?"); return; }
                int n = l.Tally(StockKey(town, g));
                if (n > 0) table.AddToCounts(item, n);
            }
            var purseOf = new DenPurse(town);
            int purse = purseOf.GetGold();
            Dictionary<string, int> before = SmugglingBehavior.Current.Count();

            InventoryState state = Game.Current.GameStateManager.CreateState<InventoryState>();
            state.InventoryMode = InventoryScreenHelper.InventoryMode.Trade;
            var logic = new InventoryLogic(town.Party);
            logic.Initialize(table, PartyBase.MainParty.ItemRoster, PartyBase.MainParty.MemberRoster, true, false, CharacterObject.PlayerCharacter,
                InventoryScreenHelper.InventoryCategoryType.None, new DenPrices(town), false, state.InventoryMode, NameOf(town));
            logic.SetInventoryListener(purseOf);
            state.InventoryLogic = logic;
            state.DoneLogicExtrasDelegate = () => Ui.Try("closing the den's shop", () =>
            {
                if (!crates) foreach (Gear g in Everything) l.Note(StockKey(town, g), table.GetItemNumber(Ledger.Item(Ledger.ItemOf(g))));
                Fenced(logic, purse);
                SmugglingBehavior.Current.Traded(town, before);
                closed?.Invoke();
            });
            _opened = logic;
            Game.Current.GameStateManager.PushState(state);
        }

        /// <summary>
        /// The trade screen shows the merchant's money only when the merchant is the town itself, or after the first deal. This
        /// tells it as soon as it is there. Called every frame, because nothing else in the campaign runs while the screen is open.
        /// </summary>
        public static void Tick()
        {
            if (_opened == null || _opened.TotalAmountChange == null) return;
            Action<int> tell = _opened.TotalAmountChange;
            int amount = _opened.TotalAmount;
            _opened = null;
            Ui.Try("showing the den's purse", () => tell(amount));
        }

        /// <summary>Selling stolen goods is Roguery. Selling anything else is not.</summary>
        private static void Fenced(InventoryLogic logic, int purse)
        {
            int paid = logic.GetSoldItems().Where(s => Ledger.WorthOf(s.Item1.EquipmentElement.Item.StringId) > 0).Sum(s => s.Item2);
            if (paid <= 0) return;
            Ledger.Learn(Math.Min(400f, Math.Min(paid, purse + Math.Max(0, logic.GetBoughtItems().Sum(s => s.Item2))) * 0.05f));
            Ledger.Current.Count("fenced");
        }
    }
}
