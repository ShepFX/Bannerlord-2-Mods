using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace ShepsRoguery
{
    /// <summary>Things that happen to a rogue on the road. Nothing repeats until everything has been seen.</summary>
    public class RoadEventsBehavior : CampaignBehaviorBase, IHasScenarios
    {
        private class RoadEvent
        {
            public string Id;
            public Func<bool> Fits;
            public Action Run;
            public RoadEvent(string id, Action run, Func<bool> fits = null) { Id = id; Run = run; Fits = fits ?? (() => true); }
        }

        private List<string> _seen = new List<string>();
        private readonly List<RoadEvent> _events;
        private int _cycle;

        private static Ledger L { get { return Ledger.Current; } }
        private static Hero Me { get { return Hero.MainHero; } }

        public RoadEventsBehavior()
        {
            _events = new List<RoadEvent>
            {
                new RoadEvent("toll", Toll), new RoadEvent("gallows", Gallows), new RoadEvent("pedlar", Pedlar), new RoadEvent("wagon", Wagon),
                new RoadEvent("fortune", FortuneTeller), new RoadEvent("dice", DiceByTheFire), new RoadEvent("runaway", Runaway), new RoadEvent("shrine", Shrine),
                new RoadEvent("messenger", Messenger), new RoadEvent("deserters", Deserters), new RoadEvent("impostor", Impostor), new RoadEvent("oldfriend", OldHand),
                new RoadEvent("grave", FreshGrave), new RoadEvent("thief", CampThief, () => Me.Gold >= 300), new RoadEvent("rival", RivalCrew, () => L.Rank >= 1),
                new RoadEvent("hunters", BountyHunters, () => Settings.BountyHunters && L.HotPlaces.Any()), new RoadEvent("apprentice", Apprentice, () => L.Rank >= 2),
                new RoadEvent("companion", CompanionsPast, () => StreetTools.CompanionHere() != null)
            };
        }

        public IEnumerable<string> Ids { get { return _events.Select(e => e.Id); } }

        public override void RegisterEvents() { CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, Hourly); }

        public override void SyncData(IDataStore store)
        {
            store.SyncData("sr_road_seen", ref _seen);
            _seen = _seen ?? new List<string>();
        }

        private void Hourly()
        {
            if (!Settings.RoadEvents || MBRandom.RandomFloat >= Settings.RoadEventDailyChance / 24f || !OnTheRoad()) return;
            Ui.Try("telling a story of the road", RunRandom);
        }

        /// <summary>Riding freely on the map, with nothing else going on.</summary>
        private static bool OnTheRoad()
        {
            MobileParty party = MobileParty.MainParty;
            return party != null && party.IsActive && L != null && Me != null && Me.IsAlive && !Me.IsPrisoner && Settlement.CurrentSettlement == null && PlayerEncounter.Current == null
                   && party.MapEvent == null && party.SiegeEvent == null && party.BesiegerCamp == null && party.AttachedTo == null && !party.IsCurrentlyAtSea
                   && Campaign.Current.CurrentMenuContext == null && !Campaign.Current.ConversationManager.IsConversationInProgress
                   && Game.Current.GameStateManager.ActiveState is MapState && !InformationManager.IsAnyInquiryActive()
                   && MBInformationManager.GetIsAnySceneNotificationActive() != true;
        }

        private void RunRandom()
        {
            List<RoadEvent> fitting = _events.Where(e => e.Fits()).ToList();
            List<RoadEvent> fresh = fitting.Where(e => !_seen.Contains(e.Id)).ToList();
            if (fresh.Count == 0)
            {
                string last = _seen.LastOrDefault();
                _seen.RemoveAll(id => id != last);
                fresh = fitting.Where(e => e.Id != last).ToList();
            }
            RoadEvent pick = StreetTools.AnyOf(fresh);
            if (pick == null) return;
            _seen.Add(pick.Id);
            L.Count("road_events");
            pick.Run();
        }

        // ---- Helpers -------------------------------------------------------------------------------------------

        private static Settlement NearTown { get { return StreetTools.Nearest(s => s.IsTown); } }
        private static int Skill(SkillObject skill, int basis, int per) { return Math.Max(5, Math.Min(95, basis + Me.GetSkillValue(skill) / per + Settings.OddsBonus)); }
        private static int Craft(int basis) { return Skill(DefaultSkills.Roguery, basis + L.Rank * 2, 4); }

        private static void Gain(int gold) { if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(null, Me, gold, true); }
        private static int Lose(int gold)
        {
            gold = Math.Min(gold, Me.Gold);
            if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(Me, null, gold, true);
            return gold;
        }
        private static void Hurt(int points) { Me.HitPoints = Math.Max(1, Me.HitPoints - points); }

        private static string Secret(Settlement near)
        {
            Hero h = StreetTools.SomeoneWithASecret(near);
            if (h == null) return "";
            L.LearnSecretOf(h);
            return "You now know a secret about " + h.Name + ". Talk to them when you want to use it.";
        }

        // ---- The events ----------------------------------------------------------------------------------------
        // The panels always begin with what the player got or lost. Remarks come last.

        private static string Town { get { return NearTown?.Name.ToString() ?? "the nearest town"; } }
        private static string Easier(int weeks) { return "Jobs in " + Town + " will be easier for " + (weeks == 2 ? "two" : "three") + " weeks."; }
        private static string OrNothing(string secret) { return secret == "" ? "You learned nothing useful." : secret; }
        private static string Dead(int men) { return men == 0 ? "" : " Men lost: " + men + "."; }

        private void Toll()
        {
            const string T = "The new toll";
            int fee = 60 + 40 * Clan.PlayerClan.Tier;
            int bluff = Craft(35);
            Ui.Ask(T, "Four men and a tree trunk are blocking the road. 'New toll,' says the biggest one. His helmet is a cooking pot.", new[]
            {
                new Choice("Pay (" + Ui.Gold(fee) + ")", "They let you through.", () => { Lose(fee); Ui.Panel(T, "You paid " + Ui.Gold(fee) + ", and they let you through.", "You are the first person who has ever paid. They thank you twice."); }, Me.Gold >= fee),
                new Choice("Say you are the toll inspector (" + bluff + "%)", "Roguery. They may pay you instead.", () =>
                {
                    if (Ledger.Roll(bluff)) { int take = Ledger.Reward(StreetTools.Between(150, 350)); Gain(take); Ledger.Learn(60f); Ui.Panel(T, "They believed you, and paid you a fine of " + Ui.Gold(take) + ".", "They have promised to buy a proper barrier."); }
                    else { StreetTools.Morale(-2f); Ui.Panel(T, "They did not believe you, and your men had to push them aside. Party morale: -2.", "You can still hear them laughing."); }
                }),
                new Choice("Hire them", "Up to four recruits, for 40 denars each.", () =>
                {
                    int joined = StreetTools.GainTroops(NearTown?.Culture?.BasicTroop, 4);
                    if (joined > 0) { int cost = Lose(joined * 40); Ui.Panel(T, "They joined your party. Recruits: " + joined + ". Cost: " + Ui.Gold(cost) + ".", "The one with the cooking pot keeps it on."); }
                    else Ui.Panel(T, "Nobody joined, because your party is full. They let you through for nothing.");
                })
            }, false);
        }

        private void Gallows()
        {
            const string T = "The crossroads";
            int cut = Craft(30);
            Ui.Ask(T, "A man is standing on a cart with a rope around his neck. Two guards are arguing about whose turn it is to drive the cart away. The man looks at you and raises his eyebrows.", new[]
            {
                new Choice("Cut him down while they argue (" + cut + "%)", "Roguery. The underworld would hear of it.", () =>
                {
                    if (Ledger.Roll(cut)) { L.AddStanding(6); Ledger.Learn(120f); Ui.Panel(T, "You saved him, and nobody saw you. Standing in the underworld: +6.", "The guards are still arguing."); }
                    else { L.AddHeat(NearTown, 15f); Hurt(10); Ui.Panel(T, "The guards saw you. He got away and so did you, but you are hurt, and the guards in " + Town + " know what you look like."); }
                }),
                new Choice("Buy him (300 denars)", "The guards have not been paid for a while.", () => { Lose(300); L.AddStanding(3); string tip = Secret(NearTown); Ui.Panel(T, "The guards took your 300 denars and let him go. Standing in the underworld: +3.", tip == "" ? "" : "He thanked you with some gossip. " + tip); }, Me.Gold >= 300),
                new Choice("Ride on", "Nothing happens.", () => Ui.Panel(T, "You rode on.", "Behind you, the argument starts again. He may be there until spring."))
            }, false);
        }

        private void Pedlar()
        {
            const string T = "The pedlar";
            int steal = Craft(35);
            Ui.Ask(T, "A pedlar with a covered tray steps out from behind a tree. 'Pots, pans,' he says loudly. Then, quietly: 'Not pots or pans.'", new[]
            {
                new Choice("Buy two sets of lockpicks (200 denars)", "Cheaper than in town.", () => { Lose(200); L.Add(Gear.Lockpicks, 2); Ui.Panel(T, "You bought two sets of lockpicks. You now have " + L.Has(Gear.Lockpicks) + "."); }, Me.Gold >= 200),
                new Choice("Buy a vial of poison (800 denars)", "Cheaper than in town. It may not be real.", () =>
                {
                    Lose(800);
                    if (Ledger.Roll(80)) { L.Add(Gear.Poison, 1); Ui.Panel(T, "You bought one vial of poison. You now have " + L.Has(Gear.Poison) + ".", "'For rats,' he said, and winked."); }
                    else { StreetTools.Morale(3f); Ui.Panel(T, "He cheated you: the vial was full of plum brandy. You lost 800 denars, but your men enjoyed it. Party morale: +3."); }
                }, Me.Gold >= 800),
                new Choice("Steal from his tray (" + steal + "%)", "Roguery. He sells forged papers, too.", () =>
                {
                    if (Ledger.Roll(steal)) { L.Add(Gear.Papers, 1); Ledger.Learn(60f); Ui.Panel(T, "You stole a set of forged papers. You now have " + L.Has(Gear.Papers) + ".", "According to them, you are a bishop."); }
                    else { int lost = Lose(StreetTools.Between(100, 250)); L.AddStanding(-1); Ui.Panel(T, "He caught you, and picked your pocket while he complained about it. You lost " + Ui.Gold(lost) + ". Standing in the underworld: -1."); }
                }),
                new Choice("Nothing today", "Nothing happens.", () => Ui.Panel(T, "You bought nothing.", "He steps back behind the tree. When you look, he is gone."))
            }, false);
        }

        private void Wagon()
        {
            const string T = "A wheel in the ditch";
            int fake = Craft(40);
            Ui.Ask(T, "A merchant's wagon has lost a wheel. He is alone, he is weeping, and he has just told you exactly how much the cargo is worth.", new[]
            {
                new Choice("Help him, honestly", "A small reward, and your men will like it.", () => { int gift = Ledger.Reward(StreetTools.Between(80, 200)); Gain(gift); StreetTools.Morale(3f); Ui.Panel(T, "You put the wheel back on. He gave you " + Ui.Gold(gift) + ". Party morale: +3.", "He called you the last honest soul in Calradia. Your men tried not to laugh."); }),
                new Choice("Help him, and rob him (" + fake + "%)", "Roguery.", () =>
                {
                    if (Ledger.Roll(fake)) { int goods = Ledger.Reward(StreetTools.Between(400, 900)); L.AddLoot(goods); Ledger.Learn(90f); Ui.Panel(T, "You mended the wheel, and robbed the wagon while you did it. Stolen goods: " + Ui.Gold(goods) + " worth.", "He was amazed at how well it rolls now."); }
                    else { L.AddHeat(NearTown, 12f); Ui.Panel(T, "He caught your men robbing the wagon, and you got nothing. The guards in " + Town + " will be more alert for a while."); }
                }),
                new Choice("Wish him luck", "Nothing happens.", () => Ui.Panel(T, "You rode on and left him there."))
            }, false);
        }

        private void FortuneTeller()
        {
            const string T = "The fortune teller";
            int charm = Skill(DefaultSkills.Charm, 30, 4);
            Ui.Ask(T, "A blind old woman by the road offers to tell your fortune for 50 denars. She has already told you the colour of your horse.", new[]
            {
                new Choice("Pay her (50 denars)", "It could be good news or bad news.", () =>
                {
                    Lose(50);
                    if (Ledger.Roll(45)) { L.Case(NearTown, 21); Ui.Panel(T, "She told you where every guard in " + Town + " sleeps, drinks and hides. " + Easier(3), "She says that the bones told her. Her nephew is one of the guards."); }
                    else if (Ledger.Roll(50)) { StreetTools.Morale(5f); Ui.Panel(T, "She promised you gold, victory and good teeth. Your men believe her. Party morale: +5."); }
                    else { StreetTools.Morale(-3f); Gain(50); Ui.Panel(T, "She looked at the bones, said nothing, and gave you your money back. Your men did not like that. Party morale: -3."); }
                }, Me.Gold >= 50),
                new Choice("Tell her fortune instead (" + charm + "%)", "Charm.", () =>
                {
                    if (Ledger.Roll(charm)) { Me.AddSkillXp(DefaultSkills.Charm, 120f); L.AddStanding(2); Ui.Panel(T, "She laughed until she had to sit down. She used to be a thief, and she still has friends. Standing in the underworld: +2."); }
                    else Ui.Panel(T, "She was not impressed. Nothing happened.", "'You will go on a long journey,' she said. 'You should start now.'");
                }),
                new Choice("Ride past", "Nothing happens.", () => Ui.Panel(T, "You rode past.", "'Mind the branch!' she called after you. It was too late."))
            }, false);
        }

        private void DiceByTheFire()
        {
            int stake = Math.Max(100, Math.Min(1000, Me.Gold / 10));
            int honest = 45, cheat = Craft(45);
            Ui.Ask("Dice by the fire", "Drovers are playing dice at their camp. They make room for you a little too quickly.", new[]
            {
                new Choice("Play fair (" + honest + "%, stake " + Ui.Gold(stake) + ")", "Luck, and nothing else.", () => Throw(stake, honest, false), Me.Gold >= stake),
                new Choice("Use your own dice (" + cheat + "%, stake " + Ui.Gold(stake) + ")", "Roguery. If they notice, they will hit you.", () => Throw(stake, cheat, true), Me.Gold >= stake),
                new Choice("Only share the fire", "Party morale: +2. You may hear some gossip.", () => { StreetTools.Morale(2f); string tip = Ledger.Roll(35) ? Secret(NearTown) : ""; Ui.Panel("Dice by the fire", "You spent a quiet evening with them. Party morale: +2.", tip != "" ? "One of them talked too much. " + tip : "They told you a great deal about cows."); })
            }, false);
        }

        private void Throw(int stake, int chance, bool loaded)
        {
            const string T = "Dice by the fire";
            if (Ledger.Roll(chance)) { Gain(stake); if (loaded) Ledger.Learn(80f); Ui.Panel(T, "You won " + Ui.Gold(stake) + "." + (loaded ? " Nobody noticed your dice." : ""), loaded ? "You lost one round on purpose, to be polite." : "You are as surprised as they are."); return; }
            Lose(stake);
            if (loaded) { Hurt(15); L.AddStanding(-1); Ui.Panel(T, "They noticed your dice. You lost " + Ui.Gold(stake) + ", and they beat you. You are hurt. Standing in the underworld: -1."); }
            else Ui.Panel(T, "You lost " + Ui.Gold(stake) + ".", "Their dice looked a little heavy.");
        }

        private void Runaway()
        {
            const string T = "Not a stable boy";
            Settlement town = NearTown;
            Ui.Ask(T, "A stable boy asks to travel with you. He has soft hands, a jewelled ring, and no idea which end of a horse to feed. He has clearly run away from a rich family.", new[]
            {
                new Choice("Take him back to his family", "They will pay you for it.", () =>
                {
                    Hero h = town?.OwnerClan?.Leader;
                    int gold = Ledger.Reward(StreetTools.Between(300, 600));
                    Gain(gold);
                    bool good = h != null && h.Clan != Clan.PlayerClan && !h.Clan.HasBloodFeudWithPlayer;
                    if (good) ChangeRelationAction.ApplyPlayerRelation(h, 5);
                    Ui.Panel(T, "His family paid you " + Ui.Gold(gold) + "." + (good ? " They are friends of " + h.Name + ", who thinks better of you now: +5." : ""), "He had run away from his own wedding. He did not say goodbye to you.");
                }),
                new Choice("Help him disappear, for the ring", "Stolen goods, and the underworld will hear of it.", () => { int goods = Ledger.Reward(StreetTools.Between(500, 900)); L.AddLoot(goods); L.AddStanding(2); Ledger.Learn(60f); Ui.Panel(T, "He got away on a barge, and you got the ring. Stolen goods: " + Ui.Gold(goods) + " worth. Standing in the underworld: +2.", "He is going to be a baker."); }),
                new Choice("Ask what he is running from", "He may tell you something useful.", () => Ui.Panel(T, "He told you everything over a cup of soup. " + OrNothing(Secret(town)), "Then he thanked you for the soup, and walked on."))
            }, false);
        }

        private void Shrine()
        {
            const string T = "The offering box";
            Ui.Ask(T, "A small shrine stands by the road. The offering box is full, the lock is bad, and nobody is in sight.", new[]
            {
                new Choice("Empty it", "Easy money. Your men will not like it.", () => { int gold = Ledger.Reward(StreetTools.Between(200, 450)); Gain(gold); StreetTools.Morale(-6f); Ledger.Learn(30f); Ui.Panel(T, "You took " + Ui.Gold(gold) + ". Your men are ashamed of you. Party morale: -6.", "That night it rained, but only on your tent."); }),
                new Choice("Leave 100 denars", "Your men will like it.", () => { Lose(100); StreetTools.Morale(6f); L.AddHeat(NearTown, -10f); Ui.Panel(T, "You gave 100 denars. Party morale: +6. The guards in " + Town + " heard of it, and are less alert.", "The priest had been standing behind the shrine the whole time."); }, Me.Gold >= 100),
                new Choice("Mend the lock", "Roguery experience.", () => { Ledger.Learn(70f); L.AddStanding(1); Ui.Panel(T, "You mended the lock, and learned something from it. Standing in the underworld: +1.", "It is the best lock for miles. You could not get into it yourself."); })
            }, false);
        }

        private void Messenger()
        {
            const string T = "A sealed letter";
            int read = Craft(35);
            Ui.Ask(T, "A royal messenger has fallen asleep under a tree. His satchel is open, and there are sealed letters in it.", new[]
            {
                new Choice("Read a letter, and seal it again (" + read + "%)", "Roguery. You may learn a secret.", () =>
                {
                    if (Ledger.Roll(read)) { Ledger.Learn(100f); string tip = Secret(NearTown); Ui.Panel(T, "You read a letter, and he did not wake up. " + OrNothing(tip), tip == "" ? "It was about drains." : "You even put his hat straight."); }
                    else { L.AddHeat(NearTown, 12f); Ui.Panel(T, "The seal broke, and he woke up. You learned nothing, and the guards in " + Town + " will be more alert for a while."); }
                }),
                new Choice("Mix up the letters", "No money in it, but people will talk about it for years.", () => { L.AddStanding(2); StreetTools.Morale(3f); Ui.Panel(T, "You put the letters in the wrong covers. Party morale: +3. Standing in the underworld: +2.", "Somewhere, a general is going to get a love poem."); }),
                new Choice("Wake him up", "He would be in great trouble without you.", () => { int gold = Ledger.Reward(100); Gain(gold); L.AddHeat(NearTown, -8f); Ui.Panel(T, "He thanked you and gave you " + Ui.Gold(gold) + ". He also put in a good word for you: the guards in " + Town + " are less alert."); })
            }, false);
        }

        private void Deserters()
        {
            const string T = "Men in the wood";
            int lead = Skill(DefaultSkills.Leadership, 35, 3);
            Ui.Ask(T, "A dozen deserters are hiding in the wood. They are hungry, and they are looking at your supply wagon.", new[]
            {
                new Choice("Offer them a place (" + lead + "%)", "Leadership. Some of them may join you.", () =>
                {
                    if (Ledger.Roll(lead)) { int joined = StreetTools.GainTroops(NearTown?.Culture?.BasicTroop, StreetTools.Between(4, 8)); Me.AddSkillXp(DefaultSkills.Leadership, 120f); Ui.Panel(T, joined > 0 ? "They agreed. Men who joined you: " + joined + "." : "They agreed, but your party is full, so nobody joined."); }
                    else { int lost = StreetTools.LoseTroops(2); Ui.Panel(T, "They said no." + (lost > 0 ? " In the night, some of your own men left with them. Men lost: " + lost + "." : "")); }
                }),
                new Choice("Sell them forged discharge papers", L.Has(Gear.Papers) > 0 ? "Uses one set of forged papers." : "You have no forged papers.", () => { L.Use(Gear.Papers); int gold = Ledger.Reward(StreetTools.Between(900, 1500)); Gain(gold); L.AddStanding(3); Ledger.Learn(90f); Ui.Panel(T, "They paid you " + Ui.Gold(gold) + " for the papers. Standing in the underworld: +3.", "One of them asked if his could say 'hero'. It does now."); }, L.Has(Gear.Papers) > 0),
                new Choice("Tell the nearest garrison", "There is a reward. The underworld will not like it.", () => { int gold = Ledger.Reward(StreetTools.Between(250, 400)); Gain(gold); L.AddStanding(-3); L.AddHeat(NearTown, -15f); Ui.Panel(T, "The garrison paid you " + Ui.Gold(gold) + ". The guards in " + Town + " are less alert. Standing in the underworld: -3."); })
            }, false);
        }

        private void Impostor()
        {
            string you = Me.Name.ToString(), T = "The famous " + you;
            int swap = Craft(30);
            Ui.Ask(T, "At an inn by the road, somebody in a feathered hat is telling everybody about your last battle, and claims to be you.", new[]
            {
                new Choice("Listen to the end", "More people will know your name.", () => { Clan.PlayerClan.AddRenown(3f); StreetTools.Morale(3f); Ui.Panel(T, "The whole inn drank to your name. Renown: +3. Party morale: +3.", "It seems that you once wrestled a bear."); }),
                new Choice("Demand a share", "It is your name, after all.", () => { int gold = Ledger.Reward(StreetTools.Between(200, 400)); Gain(gold); L.AddStanding(2); Ui.Panel(T, "The impostor paid you " + Ui.Gold(gold) + " to say nothing. Standing in the underworld: +2.", "You also get a good seat for the rest of the story."); }),
                new Choice("Let the impostor be arrested in your place (" + swap + "%)", "Roguery. Guards who are looking for you will think that they have you.", () =>
                {
                    if (Ledger.Roll(swap)) { L.HotPlaces.ToList().ForEach(s => L.AddHeat(s, -15f)); Ledger.Learn(110f); Ui.Panel(T, "It worked. The guards took the impostor away, and every place that was looking for you is less alert now.", "You held the door open for them."); }
                    else Ui.Panel(T, "It did not work, because nobody at the inn believed that it was not you up there. Nothing happened.");
                })
            }, false);
        }

        private void OldHand()
        {
            const string T = "An old thief";
            int fee = 400;
            Ui.Ask(T, "A little old man with nine fingers sits down next to you. 'You hold your knife like a farmer,' he says. 'I was a famous thief once. For " + Ui.Gold(fee) + ", I could teach you something.'", new[]
            {
                new Choice("Pay for a lesson (" + Ui.Gold(fee) + ")", "A lot of Roguery experience.", () => { Lose(fee); Ledger.Learn(500f); Ui.Panel(T, "You learned a lot. Your Roguery has improved.", "He opened your strongbox with a fish bone. By midnight, so could you."); }, Me.Gold >= fee),
                new Choice("Ask how he lost the finger", "It is a long story, but a useful one.", () => { L.Case(NearTown); Ui.Panel(T, "He told you all about breaking into the keep in " + Town + ". " + Easier(2), "It was the third window. He says that you should never trust the third window."); }),
                new Choice("Check your purse", "To be safe.", () => { Ledger.Learn(60f); int back = StreetTools.Between(20, 60); Gain(back); Ui.Panel(T, "Your purse is still there, with " + Ui.Gold(back) + " more in it than before.", "'Putting it in is the hard part,' he says."); })
            }, false);
        }

        private void FreshGrave()
        {
            const string T = "A fresh grave";
            int wait = Craft(35);
            Ui.Ask(T, "There is a fresh grave by the road, with no name on it. One of your men thinks that it is too short for a person.", new[]
            {
                new Choice("Dig", "It may be treasure. It may be a grave.", () =>
                {
                    int r = MBRandom.RandomInt(100);
                    if (r < 45) { int goods = Ledger.Reward(StreetTools.Between(700, 1500)); L.AddLoot(goods); Ledger.Learn(50f); Ui.Panel(T, "You found a buried chest. Stolen goods: " + Ui.Gold(goods) + " worth."); }
                    else if (r < 75) { StreetTools.Morale(-5f); Ui.Panel(T, "It was a real grave. You put everything back. Party morale: -5.", "Nobody spoke until supper."); }
                    else { L.Add(Gear.Rope, 1); L.Add(Gear.Lockpicks, 2); Ui.Panel(T, "Somebody had buried a thief's tools. Rope: +1. Lockpicks: +2."); }
                }),
                new Choice("Wait and see who comes (" + wait + "%)", "Roguery.", () =>
                {
                    if (Ledger.Roll(wait)) { L.AddStanding(4); int gold = Ledger.Reward(StreetTools.Between(300, 500)); Gain(gold); Ui.Panel(T, "Two smugglers came back for their goods, and paid you " + Ui.Gold(gold) + " to forget it. Standing in the underworld: +4."); }
                    else { StreetTools.Morale(-2f); Ui.Panel(T, "Nobody came, and it rained all night. Party morale: -2."); }
                }),
                new Choice("Leave it alone", "Party morale: +1.", () => { StreetTools.Morale(1f); Ui.Panel(T, "You left it alone. Party morale: +1.", "One of your men put a flower on it. The others pretended not to see."); })
            }, false);
        }

        private void CampThief()
        {
            const string T = "A thief in the camp";
            int purse = Math.Min(Me.Gold, StreetTools.Between(150, 300));
            Ui.Ask(T, "You wake up because somebody has a hand in your purse. It is a servant girl from the keep, and she is as surprised as you are.", new[]
            {
                new Choice("Show her how to do it properly", "You earn respect, and practise your Roguery.", () => { L.AddStanding(3); Ledger.Learn(80f); Ui.Panel(T, "You gave her a lesson, and she will tell people about it. Standing in the underworld: +3.", "At the end she gave you back your purse. You had not noticed that it was gone."); }),
                new Choice("Let her keep it (" + Ui.Gold(purse) + ")", "She works at the keep, and she hears things.", () => { Lose(purse); Ui.Panel(T, "She kept " + Ui.Gold(purse) + ", and told you what people talk about at the keep. " + OrNothing(Secret(NearTown))); }),
                new Choice("Shout for your guards", "You keep your money.", () => { StreetTools.Morale(2f); Ui.Panel(T, "She got away, and you kept your purse. Party morale: +2.", "Your men have not run that fast for weeks."); })
            }, false);
        }

        private void RivalCrew()
        {
            const string T = "A rival crew";
            int beat = Craft(30);
            Ui.Ask(T, "A gang of thieves on good horses rides up beside you. 'So you are the famous " + L.RankName + ",' says their leader. 'This is our road. We take a third.'", new[]
            {
                new Choice("Give them a third of your stolen goods", L.Loot > 0 ? "You lose " + Ui.Gold(L.Loot / 3) + " worth." : "You have no stolen goods, so it costs you nothing but respect.", () => { int third = L.Loot / 3; L.AddLoot(-third); L.AddStanding(-2); Ui.Panel(T, (third > 0 ? "You gave them stolen goods worth " + Ui.Gold(third) + "." : "You had nothing to give them, and they rode away.") + " Standing in the underworld: -2."); }),
                new Choice("Challenge their leader: who can rob whom? (" + beat + "%)", "Roguery. The winner keeps the other one's purse.", () =>
                {
                    if (Ledger.Roll(beat)) { int gold = Ledger.Reward(StreetTools.Between(500, 900)); Gain(gold); L.AddStanding(8); Ledger.Learn(150f); Ui.Panel(T, "You won. You took " + Ui.Gold(gold) + " from him before he had even started. Standing in the underworld: +8.", "You had his belt as well. He found out when he stood up."); }
                    else { int lost = Lose(400); L.AddStanding(-3); Ui.Panel(T, "You lost. He took " + Ui.Gold(lost) + " from you, and you never felt it. Standing in the underworld: -3."); }
                }),
                new Choice("Point at your army", "Works if you have at least 20 healthy men.", () =>
                {
                    if (PartyBase.MainParty.NumberOfHealthyMembers >= 20) { L.AddStanding(1); Ui.Panel(T, "They counted your men and rode away. Standing in the underworld: +1.", "'It is everybody's road, really,' said their leader."); }
                    else { Hurt(12); int lost = StreetTools.LoseTroops(1); Ui.Panel(T, "Your party was too small to scare them, and there was a fight. You are hurt." + Dead(lost)); }
                })
            }, false);
        }

        private void BountyHunters()
        {
            const string T = "Wanted";
            Settlement hot = L.HotPlaces.OrderByDescending(L.Heat).First();
            int price = 400 + (int)(L.Heat(hot) * 20f);
            int slip = Craft(35);
            Ui.Ask(T, "Three bounty hunters have been following you since noon. They have a poster from " + hot.Name + " with your face on it. The nose is wrong, but the rest is good.", new[]
            {
                new Choice("Pay them to go away (" + Ui.Gold(price) + ")", "They will say that you are dead, and " + hot.Name + " will be much less alert.", () => { Lose(price); L.AddHeat(hot, -30f); Ui.Panel(T, "You paid " + Ui.Gold(price) + ". They will say that you drowned, and " + hot.Name + " is much less alert now.", "They asked you how to spell your name."); }, Me.Gold >= price),
                new Choice("Lose them in the hills (" + slip + "%)", "Roguery.", () =>
                {
                    if (Ledger.Roll(slip)) { L.AddHeat(hot, -10f); Ledger.Learn(120f); L.AddStanding(2); Ui.Panel(T, "You lost them. " + hot.Name + " is a little less alert. Standing in the underworld: +2.", "By evening they were following each other."); }
                    else { Hurt(20); int lost = StreetTools.LoseTroops(2); Ui.Panel(T, "They found you, and you had to fight your way out. You are hurt." + Dead(lost)); }
                }),
                new Choice("Turn and fight", "Goes well if you have at least 15 healthy men.", () =>
                {
                    if (PartyBase.MainParty.NumberOfHealthyMembers >= 15) { int gold = Ledger.Reward(StreetTools.Between(200, 400)); Gain(gold); L.AddHeat(hot, 10f); StreetTools.Morale(3f); Ui.Panel(T, "You beat them easily, and took " + Ui.Gold(gold) + ". Party morale: +3. " + hot.Name + " is more alert now.", "You kept the poster."); }
                    else { Hurt(35); int lost = StreetTools.LoseTroops(3); Ui.Panel(T, "You had too few men. You got away, but you are badly hurt." + Dead(lost)); }
                })
            }, false);
        }

        private void Apprentice()
        {
            const string T = "An admirer";
            Ui.Ask(T, "A young man has walked for three days to find the famous " + L.RankName + ". He wants to be a thief. He has brought his own mask, and his mother knitted it.", new[]
            {
                new Choice("Send him to look around town", "Jobs there will be easier.", () => { L.Case(NearTown, 21); Ui.Panel(T, "He came back with a drawing of every door in " + Town + ". " + Easier(3), "He also wrote down what everybody had for lunch."); }),
                new Choice("Send him home with 100 denars", "Your men will like it.", () => { Lose(100); StreetTools.Morale(4f); Ui.Panel(T, "He went home to be a farmer. You gave him 100 denars. Party morale: +4."); }, Me.Gold >= 100),
                new Choice("Tell him your best stories", "He will tell everybody.", () => { L.AddStanding(4); L.AddHeat(NearTown, 6f); Ui.Panel(T, "He is telling everybody how good you are. Standing in the underworld: +4. The guards in " + Town + " have heard it as well, and are a little more alert."); })
            }, false);
        }

        private void CompanionsPast()
        {
            const string T = "An old debt";
            Hero c = StreetTools.CompanionHere();
            if (c == null) return;
            string name = c.Name.ToString();
            int crime = Math.Max(5, Math.Min(90, 40 + c.GetSkillValue(DefaultSkills.Roguery) / 3 + Settings.OddsBonus));
            Ui.Ask(T, "A stranger on the road has recognised " + name + ". 'You owe me 500 denars,' he says. 'Pay, or I will tell your friends where you got that scar.'", new[]
            {
                new Choice("Pay him (500 denars)", name + " will not forget it.", () => { Lose(500); ChangeRelationAction.ApplyPlayerRelation(c, 10); Ui.Panel(T, "You paid the 500 denars. Relation with " + name + ": +10."); }, Me.Gold >= 500),
                new Choice("Let " + name + " deal with him (" + crime + "%)", "Uses the Roguery of " + name + ", not yours.", () =>
                {
                    if (Ledger.Roll(crime)) { int gold = Ledger.Reward(StreetTools.Between(200, 500)); Gain(gold); c.AddSkillXp(DefaultSkills.Roguery, 200f); Ui.Panel(T, "It went well. The stranger left without his money, and without " + Ui.Gold(gold) + " of his own. You have it now, and " + name + " has learned something."); }
                    else { c.HitPoints = Math.Max(1, c.HitPoints - 30); Ui.Panel(T, "It went badly. The stranger had two friends with him, and " + name + " is hurt."); }
                }),
                new Choice("Ask about the scar", "Your men will enjoy the story. " + name + " will not.", () => { ChangeRelationAction.ApplyPlayerRelation(c, -5); StreetTools.Morale(3f); Ui.Panel(T, "The stranger told everybody, and then he left. Party morale: +3. Relation with " + name + ": -5.", "There was a goose, a ladder, and no trousers."); })
            }, false);
        }

        // ---- Test scenarios ------------------------------------------------------------------------------------

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("Road: a random event now", "Works anywhere, even in town.", RunRandom);
            yield return new Scenario("Road: the next event in the list", "Choose it again and again to see all " + _events.Count + " of them.", () =>
            {
                for (int tries = 0; tries < _events.Count; tries++)
                {
                    RoadEvent e = _events[_cycle++ % _events.Count];
                    if (!e.Fits()) { Ui.Log("Skipped '" + e.Id + "': it does not fit right now."); continue; }
                    Ui.Log("Road event " + ((_cycle - 1) % _events.Count + 1) + " of " + _events.Count + ": " + e.Id);
                    e.Run();
                    return;
                }
            });
            yield return new Scenario("Road: bounty hunters", "Makes the nearest town hunt for you first.", () => { L.AddHeat(NearTown, 80f / Math.Max(0.1f, Settings.HeatPerJob)); if (L.HotPlaces.Any()) BountyHunters(); });
        }
    }
}
