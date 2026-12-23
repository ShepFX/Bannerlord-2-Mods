using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>A piece of work somebody will pay for. Kept as one line of text in the save.</summary>
    public class Contract
    {
        public string Job = "", FromId = "", PlaceId = "", HeroId = "", HeroName = "", Client = "";
        public int Need = 1, Done, Pay, Standing, LastDay, Days;
        public bool Taken;

        public Settlement From { get { return Settlement.Find(FromId); } }
        public Settlement Place { get { return Settlement.Find(PlaceId); } }

        public string Write()
        {
            return string.Join("|", new[] { Job, FromId, PlaceId, HeroId, Roads.Clean(HeroName), Roads.Clean(Client), Need.ToString(), Done.ToString(), Pay.ToString(),
                Standing.ToString(), LastDay.ToString(), Days.ToString(), Taken ? "1" : "0" });
        }

        public static Contract Read(string line)
        {
            string[] p = (line ?? "").Split('|');
            if (p.Length < 13 || p[0] == "") return null;
            var c = new Contract { Job = p[0], FromId = p[1], PlaceId = p[2], HeroId = p[3], HeroName = p[4], Client = p[5], Taken = p[12] == "1" };
            int.TryParse(p[6], out c.Need); int.TryParse(p[7], out c.Done); int.TryParse(p[8], out c.Pay);
            int.TryParse(p[9], out c.Standing); int.TryParse(p[10], out c.LastDay); int.TryParse(p[11], out c.Days);
            return c;
        }
    }

    /// <summary>The work board. A contract is filled by whatever part of the mod reports the right job in the right place.</summary>
    public class ContractsBehavior : CampaignBehaviorBase, IHasScenarios
    {
        public const int MostAtOnce = 3;
        private const int BoardDays = 6;
        private List<Contract> _contracts = new List<Contract>();

        private class Kind
        {
            public string Job;
            public int Rank, Pay, Standing;
            public Kind(string job, int rank, int pay, int standing) { Job = job; Rank = rank; Pay = pay; Standing = standing; }
        }

        private static readonly Kind[] Kinds =
        {
            new Kind("pickpocket", 0, 350, 3), new Kind("con", 0, 700, 4), new Kind("rustle", 0, 650, 4), new Kind("burgle", 0, 1000, 6),
            new Kind("rumours", 1, 900, 6), new Kind("smuggle", 1, 1100, 7), new Kind("eavesdrop", 1, 1900, 10), new Kind("sabotage", 2, 2400, 12),
            new Kind("plant", 2, 2800, 14), new Kind("strongroom", 2, 3600, 16), new Kind("unrest", 3, 3200, 16), new Kind("assassinate", 3, 9000, 30)
        };

        public IEnumerable<Contract> Active { get { return _contracts.Where(c => c.Taken); } }

        public override void RegisterEvents()
        {
            News.JobDone += OnJobDone;
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, () => Ui.Try("checking contracts", Daily));
            CampaignEvents.HeroKilledEvent.AddNonSerializedListener(this, (victim, killer, detail, show) => Ui.Try("checking contracts", () => OnHeroGone(victim, killer)));
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = _contracts.Select(c => c.Write()).ToList();
            store.SyncData("sr_contracts", ref lines);
            if (store.IsLoading) _contracts = (lines ?? new List<string>()).Select(Contract.Read).Where(c => c != null).ToList();
        }

        // ---- What it says

        public static string Title(Contract c)
        {
            string place = c.Place?.Name?.ToString() ?? "somewhere that no longer exists";
            switch (c.Job)
            {
                case "pickpocket": return c.Need == 1 ? "Cut a purse in " + place : "Cut " + c.Need + " purses in " + place;
                case "con": return "Swindle the village of " + place;
                case "rustle": return "Drive off livestock from " + place;
                case "burgle": return "Burgle a house in " + place;
                case "rumours": return "Spread rumours in " + place;
                case "smuggle": return "Sell 2 or more smuggled crates at the den in " + place;
                case "eavesdrop": return "Listen at the keep of " + place;
                case "sabotage": return "Sabotage " + place;
                case "plant": return "Plant evidence in the keep of " + place;
                case "strongroom": return "Rob the strongroom of " + place;
                case "unrest": return "Stir up unrest in " + place;
                default: return "Assassinate " + c.HeroName;
            }
        }

        private static string Story(Contract c)
        {
            string place = c.Place?.Name?.ToString() ?? "", who = c.Client;
            switch (c.Job)
            {
                case "pickpocket": return Ui.One(who + " is training three apprentices and wants to show them how it is done. In " + place + ", where the purses are fat.",
                    "A letter was folded into a purse in " + place + ". " + who + " does not know whose purse, so any will do until the right one turns up.",
                    who + " has a wager on that nobody can work the market at " + place + " any more. Prove a fool wrong.");
                case "con": return Ui.One("The people of " + place + " laughed at " + who + " once. The bill has arrived.",
                    who + " has a crate of tax seals and no nerve. You bring the nerve to " + place + ".");
                case "rustle": return Ui.One(who + " knows a butcher who does not ask questions, and a herd at " + place + " that nobody guards.",
                    "A feud over a well has reached the cattle. " + who + " wants the herd at " + place + " thinned out.");
                case "burgle": return Ui.One("A merchant in " + place + " keeps two sets of books. " + who + " would like the honest one. Keep whatever else you find.",
                    who + " pawned a ring and wants it back. The house in " + place + " has a weak shutter at the back.",
                    "There is a house in " + place + " with new locks and an old dog. " + who + " wants to know what is worth a new lock.");
                case "rumours": return Ui.One(who + " would like " + place + " to hear a few things. Not all of them are lies.",
                    "The lord of " + place + " is too well liked. " + who + " wants that seen to, one tavern at a time.");
                case "smuggle": return Ui.One("The duty at the gates of " + place + " is a crime in itself, says " + who + ". Pick up crates at any den and bring them in.",
                    who + " has buyers waiting in " + place + " and a cousin at the gate who has just been transferred. Any den will load you up with crates.");
                case "eavesdrop": return Ui.One("The officers at " + place + " talk when they think nobody is listening. " + who + " pays for every word.",
                    who + " needs to know what is being planned in the keep of " + place + " before it happens.");
                case "sabotage": return Ui.One("Somebody means to march on " + place + ", and " + who + " has been paid to make it easier.",
                    who + " lost a brother building the walls of " + place + ". He never got his wages. Break something expensive.");
                case "plant": return Ui.One(who + " has some letters that should be found in the keep of " + place + ". By accident, of course.",
                    "There will be a search of the keep at " + place + " next month. " + who + " wants it to be an interesting one.");
                case "strongroom": return Ui.One("The taxes of half a province are in the strongroom at " + place + ". " + who + " knows which stair creaks.",
                    who + " made the lock on the strongroom at " + place + ", and was paid in insults. It opens for anybody who presses here. And here.");
                case "unrest": return Ui.One("Bread is dear in " + place + " and tempers are short. " + who + " will pay to see them shorter.",
                    who + " wants the crowd at " + place + " angry and does not much care about what.");
                default: return Ui.One(who + " says a name very quietly: " + c.HeroName + ". Last seen at " + place + ". How is up to you.",
                    c.HeroName + " signed an order once, and " + who + " has been saving up ever since. Last seen at " + place + ".",
                    who + " slides a drawing across the table. It is " + c.HeroName + ". The eyes have been scratched out. Last seen at " + place + ".");
            }
        }

        private static string Terms(Contract c)
        {
            string count = c.Need > 1 ? c.Done + " of " + c.Need + " done. " : "";
            return count + "Pays " + Ui.Gold(c.Pay) + " and " + c.Standing + " standing. " + (c.Taken ? "Days left: " + Math.Max(0, c.LastDay - Ledger.Today) : "You would have " + c.Days + " days") + ".";
        }

        public string Status()
        {
            List<string> lines = Active.Select(c => "- " + Title(c) + ". " + Terms(c)).ToList();
            return lines.Count == 0 ? "You have no work on." : "Work you have taken:\n" + string.Join("\n", lines);
        }

        // ---- The board

        public void ShowBoard(Settlement town)
        {
            Refresh(town);
            Ledger l = Ledger.Current;
            bool full = Active.Count() >= MostAtOnce;
            var choices = _contracts.Where(c => !c.Taken && c.FromId == town.StringId)
                .Select(c => new Choice(Title(c), Terms(c) + (full ? " You have as much work as you can carry already." : ""), () => Offer(c, town), !full)).ToList();
            if (choices.Count == 0) choices.Add(new Choice("Nothing today", "Come back in a few days.", null, false));
            if (Active.Any()) choices.Add(new Choice("Look at the work you have taken", "See how you are doing, or drop a job.", () => ShowTaken(town)));
            Ui.Ask("Work", Ui.One("The board is an old door laid across two barrels. The notes on it are held down with knives.",
                "Nobody here says who wants the work done. They only say what it is worth.",
                "A one-eyed woman runs the board. She has never written anything down in her life.") + (l.Rank == 0 ? "\n\nThey do not know you yet, so the good work stays under the table." : ""), choices);
        }

        private void Offer(Contract c, Settlement town)
        {
            Ui.Ask(Title(c), Story(c) + "\n\n" + Terms(c), new[]
            {
                new Choice("Take the job", "Letting it slip past the last day costs you standing.", () =>
                {
                    if (Active.Count() >= MostAtOnce) return;
                    c.Taken = true;
                    c.LastDay = Ledger.Today + c.Days;
                    Ui.Log("Work taken: " + Title(c) + " within " + c.Days + " days.");
                }),
                new Choice("Look at something else", "", () => ShowBoard(town))
            });
        }

        private void ShowTaken(Settlement town)
        {
            List<Choice> choices = Active.Select(c => new Choice(Title(c), Terms(c), () => Ui.Ask(Title(c), Terms(c), new[]
            {
                new Choice("Keep it", "", () => ShowTaken(town)),
                new Choice("Drop it", "Costs " + Penalty(c) + " standing. People remember who walks away.", () =>
                {
                    _contracts.Remove(c);
                    Ledger.Current.AddStanding(-Penalty(c));
                    Ui.Panel("Job dropped", "You gave up a job: " + Title(c) + ". Standing: -" + Penalty(c) + ".");
                })
            }))).ToList();
            if (choices.Count > 0) Ui.Ask("The work you have taken", "Pick a job to look at it.", choices);
        }

        private static int Penalty(Contract c) { return Math.Max(2, c.Standing / 2); }

        private void Refresh(Settlement town)
        {
            Ledger l = Ledger.Current;
            _contracts.RemoveAll(c => !c.Taken && (c.LastDay < Ledger.Today || !StillPossible(c)));
            string key = "board:" + town.StringId;
            if (l.Holds(key)) return;
            l.Hold(key, BoardDays - 1);
            _contracts.RemoveAll(c => !c.Taken && c.FromId == town.StringId);
            int wanted = l.Rank >= 2 || MBRandom.RandomFloat < 0.5f ? 3 : 2;
            // Better work turns up more often for people with a name.
            List<Kind> pool = Kinds.Where(k => k.Rank <= l.Rank).OrderByDescending(k => MBRandom.RandomFloat * (1f + k.Rank * 0.35f)).ToList();
            foreach (Kind kind in pool)
            {
                if (wanted == 0) break;
                Contract c = Make(kind, town);
                if (c == null) continue;
                _contracts.Add(c);
                wanted--;
            }
        }

        private static bool StillPossible(Contract c)
        {
            Settlement place = c.Place;
            if (c.HeroId != "") { Hero h = Hero.Find(c.HeroId); return h != null && h.IsAlive && h.Clan != null && h.Clan != Clan.PlayerClan; }
            return place != null && place.OwnerClan != Clan.PlayerClan;
        }

        private static Contract Make(Kind kind, Settlement town)
        {
            Ledger l = Ledger.Current;
            float reach = 2.5f + l.Rank * 0.5f;
            var c = new Contract { Job = kind.Job, FromId = town.StringId, Client = Roads.NameFrom(town), Standing = kind.Standing, LastDay = Ledger.Today + BoardDays };
            float pay = kind.Pay;
            Settlement place = null;
            switch (kind.Job)
            {
                case "con": case "rustle":
                    place = Pick(Roads.Near(town, Village.All.Select(v => v.Settlement).Where(s => !Roads.AtWarWithPlayer(s)), 1.5f));
                    break;
                case "assassinate":
                    Hero target = PickLord(town, l.Rank, reach + 2f);
                    if (target == null) return null;
                    place = target.CurrentSettlement;
                    c.HeroId = target.StringId;
                    c.HeroName = target.Name.ToString();
                    if (target.IsKingdomLeader) { pay *= 4f; c.Standing *= 3; }
                    else if (target.IsClanLeader) { pay *= 2f; c.Standing = c.Standing * 3 / 2; }
                    break;
                case "eavesdrop": case "strongroom": case "plant":
                    List<Settlement> keeps = Roads.Near(town, Town.AllFiefs.Select(t => t.Settlement), reach);
                    place = Pick(keeps.Where(s => !Roads.AtWarWithPlayer(s)).ToList()) ?? Pick(keeps);
                    break;
                default:
                    // Towns the player can simply walk into come first.
                    List<Settlement> towns = Roads.Near(town, Town.AllTowns.Select(t => t.Settlement), reach);
                    place = Pick(towns.Where(s => !Roads.AtWarWithPlayer(s)).ToList()) ?? Pick(towns);
                    if (kind.Job == "pickpocket") c.Need = 1 + MBRandom.RandomInt(3);
                    break;
            }
            if (place == null) return null;
            c.PlaceId = place.StringId;
            float steps = Math.Min(10f, Roads.Steps(town, place));
            c.Days = Roads.Days(steps) + 6 + (kind.Job == "assassinate" ? 25 : 0);
            pay *= c.Need * (0.85f + MBRandom.RandomFloat * 0.4f) * (1f + steps * 0.08f) * (1f + l.Rank * 0.08f);
            c.Pay = Math.Max(50, Ledger.Reward(pay) / 50 * 50);
            c.Standing += c.Need - 1;
            return c;
        }

        /// <summary>One of the nearest few.</summary>
        private static Settlement Pick(List<Settlement> near) { return near.Count == 0 ? null : near[MBRandom.RandomInt(Math.Min(4, near.Count))]; }

        private static Hero PickLord(Settlement town, int rank, float reach)
        {
            List<Hero> lords = Hero.AllAliveHeroes.Where(h => h.IsLord && h.IsActive && !h.IsChild && !h.IsPrisoner && h.Clan != null && h.Clan != Clan.PlayerClan && !h.Clan.IsEliminated
                && !h.Clan.IsBanditFaction && h.MapFaction != null && h.MapFaction != Hero.MainHero.MapFaction && h != Hero.MainHero.Spouse
                && (rank >= 5 || !h.IsKingdomLeader) && (rank >= 4 || !h.IsClanLeader)
                && h.CurrentSettlement != null && h.CurrentSettlement.IsFortification && Roads.GoodTarget(h.CurrentSettlement)).ToList();
            lords = lords.Select(h => new KeyValuePair<Hero, float>(h, Roads.Steps(town, h.CurrentSettlement))).Where(p => p.Value <= reach).OrderBy(p => p.Value).Take(12).Select(p => p.Key).ToList();
            return lords.Count == 0 ? null : lords[MBRandom.RandomInt(lords.Count)];
        }

        // ---- How it ends

        private void OnJobDone(string job, Settlement place, Hero target)
        {
            // One job fills one contract. Whoever pays most hears of it first.
            Contract c = Active.Where(x => x.Job == job && (x.HeroId != "" ? target != null && target.StringId == x.HeroId : place != null && place.StringId == x.PlaceId))
                .OrderByDescending(x => x.Pay).FirstOrDefault();
            if (c == null) return;
            c.Done++;
            if (c.Done < c.Need) { Ui.Log(Title(c) + ": " + c.Done + " of " + c.Need + " done."); return; }
            _contracts.Remove(c);
            Ledger.Current.Count("contracts");
            GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, c.Pay, true);
            Ledger.Learn(50f + c.Standing * 15f);
            Ui.Panel("Contract done", "You finished the job: " + Title(c) + ".", "You are paid " + Ui.Gold(c.Pay) + ". Standing: +" + c.Standing + ".",
                Ui.One("A boy bumps into you and runs off. For once there is more in your pocket than before.", "The money was under a stone by the bridge, just where " + c.Client + " said it would be.", ""));
            Ledger.Current.AddStanding(c.Standing);
        }

        private void OnHeroGone(Hero victim, Hero killer = null)
        {
            if (victim == null) return;
            // How it is done is up to the player: the block counts as well as a knife in the dark.
            if (killer != null && killer == Hero.MainHero) OnJobDone("assassinate", null, victim);
            List<Contract> about = _contracts.Where(c => c.HeroId == victim.StringId).ToList();
            foreach (Contract c in about.Where(c => !c.Taken)) _contracts.Remove(c);
            // A taken one is settled tomorrow, so that the player's own report of the killing can arrive first.
        }

        private void Daily()
        {
            foreach (Contract c in Active.ToList())
            {
                if (!StillPossible(c))
                {
                    _contracts.Remove(c);
                    Ui.Panel("Contract cancelled", "This job can no longer be done: " + Title(c) + ". " + (c.HeroId != "" ? c.HeroName + " is dead or out of reach, and it was not your doing." : "Things have changed there."), "You are not paid, but you lose no standing.");
                }
                else if (Ledger.Today > c.LastDay)
                {
                    _contracts.Remove(c);
                    Ledger.Current.AddStanding(-Penalty(c));
                    Ui.Panel("Contract failed", "You did not finish this job in time: " + Title(c) + ". Standing: -" + Penalty(c) + ".", c.Client + " is telling everybody that you talk better than you work.");
                }
            }
        }

        // ---- Trying it out

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("Fresh work board", "Puts new offers on the board in this town and opens it. Best with a higher rank.", () =>
            {
                Settlement town = NearestTown();
                if (town == null) return;
                Ledger.Current.Drop("board:" + town.StringId);
                ShowBoard(town);
            });
            yield return new Scenario("Finish a contract now", "Takes a small job and reports it done, to show how you get paid.", () =>
            {
                Settlement town = NearestTown();
                if (town == null) return;
                _contracts.Add(new Contract { Job = "pickpocket", FromId = town.StringId, PlaceId = town.StringId, Client = Roads.NameFrom(town), Pay = 500, Standing = 5, LastDay = Ledger.Today + 5, Days = 5, Taken = true });
                News.Report("pickpocket", town);
            });
            yield return new Scenario("Miss a deadline now", "Takes a small job that is already overdue.", () =>
            {
                Settlement town = NearestTown();
                if (town == null) return;
                _contracts.Add(new Contract { Job = "burgle", FromId = town.StringId, PlaceId = town.StringId, Client = Roads.NameFrom(town), Pay = 500, Standing = 6, LastDay = Ledger.Today - 1, Taken = true });
                Daily();
            });
        }

        public static Settlement NearestTown()
        {
            Settlement here = Settlement.CurrentSettlement;
            if (here == null || here.IsTown) return here ?? Town.AllTowns.Select(t => t.Settlement).FirstOrDefault();
            return Town.AllTowns.Select(t => t.Settlement).OrderBy(t => t.GetPosition2D.Distance(here.GetPosition2D)).FirstOrDefault();
        }
    }
}
