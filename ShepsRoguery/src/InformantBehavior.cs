using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    public class Informant
    {
        public string TownId = "", Name = "";
        public int Since, Unpaid;
        public Settlement Town { get { return Settlement.Find(TownId); } }

        public string Write() { return string.Join("|", TownId, Roads.Clean(Name), Since, Unpaid); }

        public static Informant Read(string line)
        {
            string[] p = (line ?? "").Split('|');
            if (p.Length < 4 || !int.TryParse(p[2], out int since) || !int.TryParse(p[3], out int unpaid)) return null;
            return new Informant { TownId = p[0], Name = p[1], Since = since, Unpaid = unpaid };
        }
    }

    /// <summary>Eyes and ears in other people's towns.</summary>
    public class InformantBehavior : CampaignBehaviorBase, IHasScenarios
    {
        public const int Upkeep = 20;
        private const int PatienceDays = 5;
        private const float NewsChance = 0.09f, TroubleChance = 0.008f;
        private List<Informant> _people = new List<Informant>();

        public int Count { get { return _people.Count; } }
        public static int Limit { get { return 1 + Ledger.Current.Rank; } }
        public Informant In(Settlement town) { return town == null ? null : _people.FirstOrDefault(p => p.TownId == town.StringId); }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () => Ui.Try("hearing from informants", Daily));
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = _people.Select(p => p.Write()).ToList();
            store.SyncData("sr_informants", ref lines);
            if (store.IsLoading) _people = (lines ?? new List<string>()).Select(Informant.Read).Where(p => p != null).ToList();
        }

        public string Status()
        {
            return _people.Count == 0 ? "" : "Informants (" + _people.Count + " of " + Limit + ", " + Ui.Gold(_people.Count * Upkeep) + " a day): "
                + string.Join(", ", _people.Select(p => p.Name + " in " + (p.Town?.Name.ToString() ?? "nowhere"))) + ".";
        }

        private static int Fee { get { return 500 + 150 * Ledger.Current.Tally("informants"); } }

        // ---- Hiring and firing

        public void ShowInformant(Settlement town)
        {
            Informant here = In(town);
            if (here != null)
            {
                Ui.Ask(here.Name, here.Name + " is your informant in " + town.Name + " and costs you " + Ui.Gold(Upkeep) + " a day.", new[]
                {
                    new Choice("\"Keep your eyes open.\"", "", null),
                    new Choice("\"We are done. Here is something for your trouble.\" (" + Ui.Gold(100) + ")", "A clean goodbye.", () =>
                    {
                        GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, 100);
                        _people.Remove(here);
                        Ui.Log(here.Name + " no longer works for you.");
                    }, Hero.MainHero.Gold >= 100)
                });
                return;
            }
            int fee = Math.Min(3000, Fee);
            bool room = _people.Count < Limit;
            string name = Roads.NameFrom(town);
            string trade = Ui.One("sells pies outside the keep", "empties the lord's chamber pots", "washes the garrison's shirts", "begs on the steps and is not blind at all", "delivers wine to people who should not be drinking it", "rings the bells and sees everything from up there");
            Ui.Ask("An informant in " + town.Name, name + " " + trade + ", and hears more than anybody would like.\n\nAn informant tells you when " + town.Name
                + " is worth a visit, what its lords are hiding, and when they are looking for you. You can have " + Limit + " at your rank.", new[]
            {
                new Choice("Hire " + name + " (" + Ui.Gold(fee) + ")", room ? "And " + Ui.Gold(Upkeep) + " a day after that." : "You already have as many as you can keep in line.", () =>
                {
                    if (_people.Count >= Limit || In(town) != null) return;
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, fee);
                    _people.Add(new Informant { TownId = town.StringId, Name = name, Since = Ledger.Today });
                    Ledger.Current.Count("informants");
                    Ledger.Learn(40f);
                    Ui.Panel("Informant hired", name + " now works for you in " + town.Name + " for " + Ui.Gold(Upkeep) + " a day, and will send you news from time to time.");
                }, room && Hero.MainHero.Gold >= fee)
            });
        }

        // ---- What they send

        private void Daily()
        {
            bool panelShown = false;
            foreach (Informant p in _people.ToList())
            {
                Settlement town = p.Town;
                if (town == null) { _people.Remove(p); continue; }
                if (Hero.MainHero.Gold >= Upkeep)
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Upkeep, true);
                    p.Unpaid = 0;
                }
                else if (++p.Unpaid > PatienceDays)
                {
                    _people.Remove(p);
                    Ui.Log(p.Name + " in " + town.Name + " has not been paid for days, and has stopped working for you.");
                    continue;
                }
                if (panelShown || Hero.MainHero.IsPrisoner) continue;
                if (MBRandom.RandomFloat < TroubleChance * (1f + Ledger.Current.Heat(town) / 25f)) { GoesWrong(p, town); panelShown = true; }
                else if (MBRandom.RandomFloat < NewsChance) { Send(p, town); panelShown = true; }
            }
        }

        private void Send(Informant p, Settlement town)
        {
            Ledger l = Ledger.Current;
            string from = "Word from " + town.Name;
            if (l.Heat(town) >= 40f && MBRandom.RandomFloat < 0.6f)
            {
                l.AddHeat(town, -15f);
                Ui.Panel(from, "The hunt for you in " + town.Name + " has cooled. Heat: -15.", p.Name + " told the watch to look for a tall stranger with a limp.");
                return;
            }
            Hero lord = town.HeroesWithoutParty.Concat(town.Parties.Select(x => x.LeaderHero)).Concat(town.OwnerClan == null ? new Hero[0] : new[] { town.OwnerClan.Leader })
                .Where(h => h != null && h.IsAlive && h.IsLord && !h.IsChild && h.Clan != null && h.Clan != Clan.PlayerClan && !l.KnowsSecretOf(h)).OrderBy(h => MBRandom.RandomFloat).FirstOrDefault();
            int kind = MBRandom.RandomInt(3);
            if (kind == 0 && lord != null)
            {
                l.LearnSecretOf(lord);
                Ledger.Learn(30f);
                Ui.Panel(from, "You now know a secret about " + lord.Name + ". Talk to " + lord.Name + " to use it.",
                    p.Name + Ui.One(" found half a letter in a fireplace. The interesting half.", " carried a tray into the wrong room at the right moment.", " bought the right servant enough wine."));
            }
            else if (kind == 1 || l.Cased(town))
            {
                int worth = Ledger.Reward(150 + 120 * l.Rank + MBRandom.RandomInt(300));
                l.AddLoot(worth);
                Ui.Panel(from, p.Name + " sent you stolen goods worth " + Ui.Gold(worth) + ". They are in your baggage. Sell them at any thieves' den.",
                    Ui.One("Nobody has missed them yet.", ""));
            }
            else
            {
                l.Case(town, 14);
                Ui.Panel(from, town.Name + " is cased. Every job there is easier for 14 days.", p.Name + Ui.One(" sent you a drawing of every lock in the keep.", " wrote down who guards what, and when they sleep."));
            }
        }

        private void GoesWrong(Informant p, Settlement town)
        {
            _people.Remove(p);
            Ledger l = Ledger.Current;
            if (MBRandom.RandomFloat < 0.4f)
            {
                l.AddHeat(town, 25f);
                Ui.Panel("Betrayed", p.Name + " has sold you out to the watch in " + town.Name + " and no longer works for you. They know your face now. Heat there: +" + (int)(25f * Settings.HeatPerJob) + ".");
                return;
            }
            int ransom = 600 + 200 * l.Rank;
            Ui.Ask("Caught in " + town.Name, "The watch has arrested your informant " + p.Name + ". If you do nothing, " + p.Name + " will tell them about you.", new[]
            {
                new Choice("Buy " + p.Name + " out (" + Ui.Gold(ransom) + ")", "You keep your informant, and people hear that you look after your own.", () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, ransom);
                    if (In(town) == null) _people.Add(p);
                    l.AddStanding(3);
                    Ui.Log(p.Name + " is back on the streets of " + town.Name + ". Standing: +3.");
                }, Hero.MainHero.Gold >= ransom),
                l.Has(Gear.Papers) > 0 ? new Choice("Send forged papers for a transfer", "Uses up one set.", () =>
                {
                    l.Use(Gear.Papers);
                    if (In(town) == null) _people.Add(p);
                    l.AddStanding(4);
                    Ui.Panel("Your informant is free", "The papers worked and " + p.Name + " still works for you. Standing: +4. One set of forged papers is gone.", "The watch signed " + p.Name + " over to an officer who does not exist.");
                }) : null,
                new Choice("Say you never heard the name", "You lose the informant and 3 standing, and the town looks for you.", () =>
                {
                    l.AddHeat(town, 20f);
                    l.AddStanding(-3);
                    Ui.Panel("You leave your informant behind", p.Name + " no longer works for you and has given the watch your name. Standing: -3. Heat in " + town.Name + ": +" + (int)(20f * Settings.HeatPerJob) + ".");
                })
            }, false);
        }

        // ---- Trying it out

        private Informant Anybody()
        {
            Settlement town = ContractsBehavior.NearestTown();
            if (town == null) return null;
            Informant p = In(town);
            if (p == null) _people.Add(p = new Informant { TownId = town.StringId, Name = Roads.NameFrom(town), Since = Ledger.Today });
            return p;
        }

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("News from an informant", "Hires one here if needed, and has them report at once. Try it a few times.", () => { Informant p = Anybody(); if (p != null) Send(p, p.Town); });
            yield return new Scenario("An informant in trouble", "Yours is caught, or sells you out.", () => { Informant p = Anybody(); if (p != null) GoesWrong(p, p.Town); });
        }
    }
}
