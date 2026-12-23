using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;

namespace ShepsRoguery
{
    /// <summary>
    /// Everything the mod remembers. All of it is plain text and numbers in the save, so no save definer is needed. Tools and
    /// stolen goods are real items in the player's baggage; without the mod the game turns them into worthless trash items.
    /// </summary>
    public class Ledger : CampaignBehaviorBase
    {
        public static Ledger Current { get; private set; }

        /// <summary>The kinds of stolen goods, dearest first, and what an honest merchant would pay for one.</summary>
        public static readonly KeyValuePair<string, int>[] Goods =
        {
            new KeyValuePair<string, int>("sr_jewels", 500), new KeyValuePair<string, int>("sr_goblets", 100), new KeyValuePair<string, int>("sr_spoons", 25)
        };

        // Tools and goods that are not items yet: from a save of version 0.1.0, or the small change of the last haul.
        private int[] _gear = new int[4];
        private int _loot;
        private int _standing, _announced;
        private Dictionary<string, float> _heat = new Dictionary<string, float>();       // settlement id > 0..100
        private Dictionary<string, int> _until = new Dictionary<string, int>();          // key > last day it holds
        private Dictionary<string, int> _tally = new Dictionary<string, int>();          // statistics

        public Ledger() { Current = this; }

        public static int Today { get { return (int)CampaignTime.Now.ToDays; } }
        public static int Roguery { get { return Hero.MainHero.GetSkillValue(DefaultSkills.Roguery); } }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, Daily);
            CampaignEvents.ConversationEnded.AddNonSerializedListener(this, _ => Ui.ConversationOver());
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, _ => Ui.Try("packing your tools", Pack));
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = Write();
            store.SyncData("sr_ledger", ref lines);
            if (store.IsLoading) Read(lines ?? new List<string>());
        }

        public List<string> Write()
        {
            var c = CultureInfo.InvariantCulture;
            var lines = new List<string> { "n|" + string.Join("|", _gear) + "|" + _standing + "|" + _loot + "|" + _announced };
            lines.AddRange(_heat.Select(p => "h|" + p.Key + "|" + p.Value.ToString(c)));
            lines.AddRange(_until.Select(p => "u|" + p.Key + "|" + p.Value));
            lines.AddRange(_tally.Select(p => "t|" + p.Key + "|" + p.Value));
            return lines;
        }

        public void Read(List<string> lines)
        {
            var c = CultureInfo.InvariantCulture;
            _gear = new int[4]; _standing = _loot = _announced = 0;
            _heat.Clear(); _until.Clear(); _tally.Clear();
            foreach (string[] p in lines.Where(l => l != null).Select(l => l.Split('|')))
            {
                if (p[0] == "n" && p.Length >= 8)
                {
                    for (int i = 0; i < 4; i++) int.TryParse(p[1 + i], out _gear[i]);
                    int.TryParse(p[5], out _standing); int.TryParse(p[6], out _loot); int.TryParse(p[7], out _announced);
                }
                else if (p.Length < 3) continue;
                else if (p[0] == "h" && float.TryParse(p[2], NumberStyles.Float, c, out float f)) _heat[p[1]] = f;
                else if (p[0] == "u" && int.TryParse(p[2], out int day)) _until[p[1]] = day;
                else if (p[0] == "t" && int.TryParse(p[2], out int n)) _tally[p[1]] = n;
            }
        }

        // ---- Gear, loot and standing

        /// <summary>Where the items are. Null until the campaign is running.</summary>
        private static ItemRoster Baggage { get { return Campaign.Current?.MainParty?.ItemRoster; } }

        public static string ItemOf(Gear gear)
        {
            switch (gear)
            {
                case Gear.Lockpicks: return "sr_lockpicks";
                case Gear.Poison: return "sr_poison";
                case Gear.Papers: return "sr_papers";
                default: return "sr_rope";
            }
        }

        public static ItemObject Item(string id) { return MBObjectManager.Instance?.GetObject<ItemObject>(id); }

        /// <summary>What one of these is honestly worth, or 0 if it is not stolen goods.</summary>
        public static int WorthOf(string itemId) { return Goods.Where(g => g.Key == itemId).Select(g => g.Value).FirstOrDefault(); }

        private static int Carried(string id)
        {
            ItemObject item = Baggage == null ? null : Item(id);
            return item == null ? 0 : Baggage.GetItemNumber(item);
        }

        /// <summary>Puts items into the baggage or takes them out. False if there is nowhere to put them.</summary>
        private static bool Move(string id, int amount)
        {
            ItemObject item = Baggage == null ? null : Item(id);
            if (item == null) return false;
            amount = Math.Max(amount, -Baggage.GetItemNumber(item));
            if (amount != 0) Baggage.AddToCounts(item, amount);
            return true;
        }

        /// <summary>Turns bare numbers into items, as far as that is possible.</summary>
        private void Pack()
        {
            for (int i = 0; i < _gear.Length; i++) if (_gear[i] > 0 && Move(ItemOf((Gear)i), _gear[i])) _gear[i] = 0;
            foreach (KeyValuePair<string, int> g in Goods)
            {
                int n = _loot / g.Value;
                if (n > 0 && Move(g.Key, n)) _loot -= n * g.Value;
            }
        }

        public int Has(Gear gear) { return _gear[(int)gear] + Carried(ItemOf(gear)); }

        public void Add(Gear gear, int amount)
        {
            if (amount > 0) { _gear[(int)gear] += amount; Pack(); return; }
            int bare = Math.Min(-amount, _gear[(int)gear]);
            _gear[(int)gear] -= bare;
            Move(ItemOf(gear), amount + bare);
        }

        /// <summary>Uses one up. False if there was none.</summary>
        public bool Use(Gear gear)
        {
            if (Has(gear) <= 0) return false;
            Add(gear, -1);
            return true;
        }

        /// <summary>Stolen goods waiting for a fence, in denars of honest value.</summary>
        public int Loot
        {
            get
            {
                int items = Goods.Sum(g => Carried(g.Key) * g.Value), smallest = Goods[Goods.Length - 1].Value;
                return items + (_loot >= smallest || Baggage == null ? _loot : 0);          // small change is not worth mentioning
            }
        }

        /// <summary>More stolen goods, or fewer. Whoever takes a part of something dear leaves the rest in smaller pieces.</summary>
        public void AddLoot(int value)
        {
            if (value < 0)
            {
                int left = Math.Min(-value, Loot);
                int bare = Math.Min(left, _loot);
                _loot -= bare;
                left -= bare;
                foreach (KeyValuePair<string, int> g in Goods)
                {
                    int n = Math.Min(left / g.Value, Carried(g.Key));
                    Move(g.Key, -n);
                    left -= n * g.Value;
                }
                if (left <= 0) return;
                KeyValuePair<string, int> broken = Goods.LastOrDefault(g => g.Value > left && Carried(g.Key) > 0);
                if (broken.Key == null) return;
                Move(broken.Key, -1);
                value = broken.Value - left;
            }
            _loot += value;
            Pack();
        }

        /// <summary>"2 x Stolen Jewellery, 1 x Stolen Goblet", for the player to read.</summary>
        public string LootList()
        {
            return string.Join(", ", Goods.Select(g => new { g.Key, N = Carried(g.Key) }).Where(g => g.N > 0).Select(g => g.N + " x " + Item(g.Key).Name));
        }

        public int Standing { get { return _standing; } }
        public int Rank { get { return Rules.RankOf(_standing); } }
        public string RankName { get { return Rules.Ranks[Rank]; } }

        /// <summary>The underworld thinks more (or less) of the player. Announces a new rank.</summary>
        public void AddStanding(int amount)
        {
            _standing = Math.Max(0, _standing + amount);
            if (Rank <= _announced) return;
            _announced = Rank;
            Ui.Panel("New rank: " + RankName, "You have made a name for yourself among thieves. You are now a " + RankName + ".",
                "Every job is a little easier, fences pay you more, and better work comes your way.",
                Rules.NextRankAt(_standing) > 0 ? "Standing: " + _standing + ". Next rank at " + Rules.NextRankAt(_standing) + "." : "Standing: " + _standing + ". This is the highest rank there is.");
        }

        public static void Learn(float xp) { Hero.MainHero.AddSkillXp(DefaultSkills.Roguery, xp); }

        // ---- Heat: how alert a place is

        public float Heat(Settlement s) { return s != null && _heat.TryGetValue(s.StringId, out float h) ? h : 0f; }

        public void AddHeat(Settlement s, float amount)
        {
            if (s == null) return;
            if (amount > 0) amount *= Settings.HeatPerJob;
            float h = Math.Max(0f, Math.Min(100f, Heat(s) + amount));
            if (h <= 0f) _heat.Remove(s.StringId); else _heat[s.StringId] = h;
        }

        public IEnumerable<Settlement> HotPlaces { get { return _heat.Where(p => p.Value >= 25f).Select(p => Settlement.Find(p.Key)).Where(s => s != null).ToList(); } }

        // ---- Things that hold for a while: "cased:town_V1", "secret:lord_1_1", "busy:burgle:town_V1"

        public bool Holds(string key) { return _until.TryGetValue(key, out int day) && day >= Today; }
        public void Hold(string key, int days) { _until[key] = Math.Max(Holds(key) ? _until[key] : 0, Today + days); }
        public void Drop(string key) { _until.Remove(key); }
        public int DaysLeft(string key) { return Holds(key) ? _until[key] - Today : 0; }
        public IEnumerable<string> Held(string prefix) { return _until.Keys.Where(k => k.StartsWith(prefix) && Holds(k)).Select(k => k.Substring(prefix.Length)).ToList(); }

        public bool Cased(Settlement s) { return s != null && Holds("cased:" + s.StringId); }
        public void Case(Settlement s, int days = 14) { if (s != null) Hold("cased:" + s.StringId, days); }

        /// <summary>The player knows something damaging about this person.</summary>
        public bool KnowsSecretOf(Hero h) { return h != null && Holds("secret:" + h.StringId); }
        public void LearnSecretOf(Hero h, int days = 84) { if (h != null) Hold("secret:" + h.StringId, days); }
        public void SpendSecretOf(Hero h) { if (h != null) Drop("secret:" + h.StringId); }

        // ---- Statistics

        public int Tally(string key) { return _tally.TryGetValue(key, out int n) ? n : 0; }
        public void Count(string key) { _tally[key] = Tally(key) + 1; }
        public void Note(string key, int n) { if (n == 0) _tally.Remove(key); else _tally[key] = n; }

        // ---- Shared odds

        /// <summary>The player's chance at a job here, in percent.</summary>
        public int Chance(Settlement s, int difficulty, int helps = 0)
        {
            return Rules.Chance(difficulty, Roguery, Heat(s), Cased(s), Rank, helps + Settings.OddsBonus);
        }

        public static bool Roll(int chance) { return MBRandom.RandomFloat * 100f < chance; }
        public static int Reward(float amount) { return Math.Max(1, (int)(amount * Settings.RewardMultiplier)); }

        private void Daily()
        {
            foreach (string id in _heat.Keys.ToList())
            {
                _heat[id] -= Settings.HeatLostPerDay;
                if (_heat[id] <= 0f) _heat.Remove(id);
            }
            foreach (string key in _until.Where(p => p.Value < Today).Select(p => p.Key).ToList()) _until.Remove(key);
        }
    }
}
