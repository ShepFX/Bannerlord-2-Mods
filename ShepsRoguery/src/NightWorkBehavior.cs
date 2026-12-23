using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Settlements.Locations;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace ShepsRoguery
{
    /// <summary>
    /// Night jobs in towns, castles and villages: choosing one, doing it in person or by a roll of the dice, and what comes
    /// of it. The jobs themselves are in NightJob.cs, the playable missions in NightMission.cs.
    /// </summary>
    public class NightWorkBehavior : CampaignBehaviorBase, IHasScenarios
    {
        public const string Menu = "sr_night", ReadyMenu = "sr_night_ready", AfterMenu = "sr_night_after";
        private const string BusyKey = "busy:night:";

        public static NightWorkBehavior Current { get; private set; }

        // Only while a job is under way.
        private NightJob _job;
        private string _back;
        private bool _inMission, _over, _seen;
        private Outcome _outcome;
        private string _saved = "";                             // read from the save, until the campaign is ready to look people up

        public NightWorkBehavior() { Current = this; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
            CampaignEvents.CanHeroDieEvent.AddNonSerializedListener(this, CanHeroDie);
        }

        public override void SyncData(IDataStore store)
        {
            string line = _saved != "" ? _saved : _job == null && _back == null ? "" : (_back ?? "") + "|" + (int)_outcome + "|" + (_seen ? "1" : "0") + "|" + (_over ? "1" : "0") + "|" + (_job?.Write() ?? "");
            store.SyncData("sr_night_job", ref line);
            if (store.IsLoading) _saved = line ?? "";
        }

        private void Restore()
        {
            if (_saved == "") return;
            string[] p = _saved.Split('|');
            _saved = "";
            if (p.Length < 5) return;
            _back = p[0] == "" ? null : p[0];
            _job = NightJob.Read(p.Skip(4).ToArray());
            int.TryParse(p[1], out int outcome);
            _outcome = (Outcome)outcome;
            _seen = p[2] == "1";
            _over = p[3] == "1" && _job != null;
        }

        /// <summary>As in the game's own prison breaks, the player can be beaten here but not killed for good.</summary>
        private void CanHeroDie(Hero hero, KillCharacterAction.KillCharacterActionDetail detail, ref bool result)
        {
            if (_inMission && hero == Hero.MainHero && detail == KillCharacterAction.KillCharacterActionDetail.DiedInBattle) result = false;
        }

        // ---- Menus

        private void AddMenus(CampaignGameStarter s)
        {
            foreach (string menu in new[] { "town", "castle", "village", "town_enemy_town_keep", "castle_enemy_keep" })
            {
                string from = menu;
                s.AddGameMenuOption(menu, "sr_night_" + menu, "{=!}Night work", args => CanOffer(args, false), _ => Enter(from), false, menu.EndsWith("keep") ? 1 : 4);
            }
            foreach (string menu in new[] { "town_outside", "castle_outside" })
            {
                string from = menu;
                s.AddGameMenuOption(menu, "sr_climb_" + menu, "{=!}Climb the wall with a rope", CanClimb, _ => Enter(from), false, 3);
            }

            s.AddGameMenu(Menu, "{=!}{SR_NIGHT_TEXT}", InitNight);
            Offer(s, "sr_night_kill", "{=!}Kill somebody", GameMenuOption.LeaveType.HostileAction, ChooseVictim, false);
            Offer(s, "sr_night_tax", "{=!}Rob the tax collector", GameMenuOption.LeaveType.SneakIn, () => Ready(Make(JobKind.Strongroom, 36)), true);
            Offer(s, "sr_night_rob", "{=!}Rob the strongroom", GameMenuOption.LeaveType.SneakIn, () => Ready(Make(JobKind.Strongroom, 40)), false);
            Offer(s, "sr_night_listen", "{=!}Listen at the right door", GameMenuOption.LeaveType.SneakIn, () => Ready(Make(JobKind.Eavesdrop, 20)));
            Offer(s, "sr_night_plant", "{=!}Plant a letter that ruins somebody", GameMenuOption.LeaveType.SneakIn, ChooseScapegoat, false);
            Offer(s, "sr_night_ruin", "{=!}Sabotage", GameMenuOption.LeaveType.Devastate, ChooseMischief, false);
            s.AddGameMenuOption(Menu, "sr_night_back", "{=!}Leave it for another night", args => Leave(args), _ => GoBack(), true);

            s.AddGameMenu(ReadyMenu, "{=!}{SR_READY_TEXT}", InitReady);
            s.AddGameMenuOption(ReadyMenu, "sr_ready_live", "{=!}Go in yourself", CanGoLive, _ => GoLive());
            s.AddGameMenuOption(ReadyMenu, "sr_ready_quick", "{=!}Do it the quick way ({SR_ODDS}%)", args => CanGoQuick(args, 0, "SR_ODDS"), _ => GoQuick(0));
            s.AddGameMenuOption(ReadyMenu, "sr_ready_poison", "{=!}Use poison instead of a blade ({SR_ODDS_POISON}%)", args => _job != null && _job.Kind == JobKind.Assassinate
                && Ledger.Current.Has(Gear.Poison) > 0 && CanGoQuick(args, 20, "SR_ODDS_POISON"), _ => GoQuick(20, true));
            s.AddGameMenuOption(ReadyMenu, "sr_ready_back", "{=!}Think again", args => Leave(args), _ => { _job = null; GameMenu.SwitchToMenu(Menu); }, true);

            s.AddGameMenu(AfterMenu, "{=!}{SR_AFTER_TEXT}", InitAfter);
            s.AddGameMenuOption(AfterMenu, "sr_after_head", "{=!}Take the head with you", args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.HostileAction;
                args.Tooltip = new TextObject("{=!}Heads Will Roll is installed: show it, sell it, or give it back to the family.");
                return _over && _outcome == Outcome.Success && _job.Kind == JobKind.Assassinate && _job.Target.IsLord && _job.Target.IsAlive && HeadsBridge.Available;
            }, _ => Settle(true));
            s.AddGameMenuOption(AfterMenu, "sr_after_continue", "{=!}Continue", args =>
            {
                args.optionLeaveType = GameMenuOption.LeaveType.Continue;
                return true;
            }, _ => Settle(false));
        }

        /// <summary>A job on the list; village says whether it is for villages, for keeps, or (null) for both.</summary>
        private void Offer(CampaignGameStarter s, string id, string text, GameMenuOption.LeaveType icon, Action then, bool? village = null)
        {
            s.AddGameMenuOption(Menu, id, text, args =>
            {
                if (village != null && Settlement.CurrentSettlement?.IsVillage != village) return false;
                args.optionLeaveType = icon;
                int days = Ledger.Current.DaysLeft(BusyKey + Settlement.CurrentSettlement?.StringId);
                if (Ledger.Current.Holds(BusyKey + Settlement.CurrentSettlement?.StringId))
                    Disable(args, "They have not forgotten your last visit. Give it " + (days <= 1 ? "another day." : days + " days."));
                return true;
            }, _ => Ui.Try("planning a night job", then));
        }

        private static bool Leave(MenuCallbackArgs args)
        {
            args.optionLeaveType = GameMenuOption.LeaveType.Leave;
            return true;
        }

        private static void Disable(MenuCallbackArgs args, string why)
        {
            args.IsEnabled = false;
            args.Tooltip = new TextObject("{=!}" + why);
        }

        /// <summary>Whether this is somewhere a night job can happen at all.</summary>
        private static bool Suitable(Settlement s)
        {
            return s != null && (s.IsFortification && s.Town != null && s.SiegeEvent == null || s.IsVillage && s.Village.VillageState == Village.VillageStates.Normal) && s.Party.MapEvent == null && PlayerEncounter.Current != null
                   && PlayerEncounter.LocationEncounter != null && LocationComplex.Current != null && MobileParty.MainParty.MapEvent == null
                   && !Hero.MainHero.IsPrisoner && !MobileParty.MainParty.IsCurrentlyAtSea;
        }

        private static bool CanOffer(MenuCallbackArgs args, bool climbing)
        {
            Settlement here = Settlement.CurrentSettlement;
            if (!Suitable(here) || here.OwnerClan == Clan.PlayerClan) return false;
            args.optionLeaveType = GameMenuOption.LeaveType.SneakIn;
            Army army = MobileParty.MainParty.Army;
            if (Hero.MainHero.IsWounded) Disable(args, "You are in no state to climb stairs, let alone walls.");
            else if (army != null && army.LeaderParty != MobileParty.MainParty) Disable(args, "Your army commander would notice you were gone.");
            else if (!climbing) args.Tooltip = new TextObject(here.IsVillage ? "{=!}Robbing and listening, once the lamps are out." : "{=!}Killing, stealing, listening and lying, once the lamps are out.");
            return true;
        }

        private static bool CanClimb(MenuCallbackArgs args)
        {
            if (!CanOffer(args, true)) return false;
            if (!args.IsEnabled) return true;
            if (Ledger.Current.Has(Gear.Rope) == 0) Disable(args, "You need a rope and hook. A thieves' den will sell you one.");
            else if (!CampaignTime.Now.IsNightTime) Disable(args, "Wait for dark. A man on a wall at noon is a target.");
            else args.Tooltip = new TextObject("{=!}Uses up one rope and hook once you start a job.");
            return true;
        }

        private void Enter(string from)
        {
            _saved = "";                                         // a new visit: whatever an old save still remembers is over
            _back = from;
            _job = null;
            _over = false;
            GameMenu.SwitchToMenu(Menu);
        }

        private bool CameOverWall { get { return _back == "town_outside" || _back == "castle_outside"; } }

        /// <summary>Where the back option leads. A loaded save has forgotten, so it is worked out from who may be here.</summary>
        private string Back
        {
            get
            {
                if (_back != null) return _back;
                Settlement s = Settlement.CurrentSettlement;
                string kind = s != null && s.IsVillage ? "village" : s != null && s.IsCastle ? "castle" : "town";
                if (s == null || s.IsVillage || Campaign.Current.IsMainHeroDisguised) return kind;
                Campaign.Current.Models.SettlementAccessModel.CanMainHeroEnterSettlement(s, out var access);
                return access.AccessLevel == TaleWorlds.CampaignSystem.ComponentInterfaces.SettlementAccessModel.AccessLevel.FullAccess ? kind : kind + "_outside";
            }
        }

        private void GoBack()
        {
            string back = Back;
            Forget();
            GameMenu.SwitchToMenu(back);
        }

        private void Forget() { _job = null; _back = null; _over = false; _seen = false; }

        /// <summary>After a job: back to the town if the player walked in openly, otherwise out of the gate before dawn.</summary>
        private void Depart()
        {
            string back = Back;
            Forget();
            Depart(back);
        }

        private static void Depart(string back)
        {
            if (Hero.MainHero.IsPrisoner || PlayerEncounter.Current == null) return;
            // The crime was bad enough to start a war, and the game is already showing the player out.
            if (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId == "fortification_crime_rating") return;
            if (back == "town" || back == "castle" || back == "village") { GameMenu.SwitchToMenu(back); return; }
            PlayerEncounter.LeaveSettlement();
            PlayerEncounter.Finish();
        }

        private static void Background(MenuCallbackArgs args)
        {
            string mesh = Settlement.CurrentSettlement?.SettlementComponent?.WaitMeshName;
            if (!string.IsNullOrEmpty(mesh)) args.MenuContext.SetBackgroundMeshName(mesh);
        }

        private void InitNight(MenuCallbackArgs args)
        {
            Background(args);
            Restore();
            Settlement here = Settlement.CurrentSettlement;
            Ledger l = Ledger.Current;
            args.MenuTitle = new TextObject("{=!}Night work");
            Ui.Set("SR_NIGHT_TEXT", (here.IsVillage ? "You wait until the last lamp in " + here.Name + " goes out. Then there is only you, the militia, and whatever you came for."
                : "You wait for dark. Then there are the streets, the great hall and the vaults under the keep, and every job may take you to a different one. "
                + (CameOverWall ? "Your hook has found the wall of " + here.Name + "." : "You know ways in that the guards of " + here.Name + " do not."))
                + "\n \nThe place is " + Rules.HeatWord(l.Heat(here)) + (l.Cased(here) ? ", and you have learnt its habits." : ".")
                + " You are known in the right cellars as a " + l.RankName + ".");
        }

        private void InitReady(MenuCallbackArgs args)
        {
            Background(args);
            Restore();
            if (_job == null) { GameMenu.SwitchToMenu(Menu); return; }
            args.MenuTitle = new TextObject("{=!}" + _job.Title);
            Ui.Set("SR_READY_TEXT", Plan(_job) + "\n \nGo in yourself and it depends on your own feet and nerve. The quick way leaves it to your Roguery, your name, and luck."
                + (_job.Cased ? " You have cased the place, so there will be fewer surprises." : ""));
        }

        private void InitAfter(MenuCallbackArgs args)
        {
            Background(args);
            Restore();
            if (!_over || _job == null) { GameMenu.SwitchToMenu(Back); return; }
            args.MenuTitle = new TextObject("{=!}" + _job.Title);
            Ui.Set("SR_AFTER_TEXT", Aftermath(_job));
        }

        // ---- Choosing a job

        private NightJob Make(JobKind kind, int difficulty, Hero target = null)
        {
            Settlement here = Settlement.CurrentSettlement;
            Ledger l = Ledger.Current;
            int guards = Settings.MissionGuards - (l.Cased(here) ? 2 : 0) + (l.Heat(here) >= 50f ? 2 : 0) + (target != null && target.IsKingdomLeader && kind == JobKind.Assassinate ? 2 : 0);
            return new NightJob
            {
                Kind = kind, Place = here, Target = target, Difficulty = difficulty, Cased = l.Cased(here),
                Spot = NightPlaces.Pick(here), Guards = Math.Max(1, Math.Min(12, guards)), Severity = kind == JobKind.Assassinate ? 2f : kind == JobKind.Eavesdrop ? 0.7f : 1f
            };
        }

        private void Ready(NightJob job)
        {
            _job = job;
            GameMenu.SwitchToMenu(ReadyMenu);
        }

        private static bool CanBeKilled(Hero h)
        {
            return h != null && h.IsAlive && !h.IsChild && !h.IsPrisoner && h != Hero.MainHero && h.Clan != Clan.PlayerClan && !h.IsPlayerCompanion
                   && h.PartyBelongedTo?.MapEvent == null && h.PartyBelongedTo?.SiegeEvent == null && h.DeathMark == KillCharacterAction.KillCharacterActionDetail.None
                   && (h.IsLord || (h.IsNotable && h.Issue == null));
        }

        /// <summary>Lords staying here first, then notables who are not in the middle of asking somebody for help.</summary>
        public static List<Hero> VictimsAt(Settlement s)
        {
            return s.HeroesWithoutParty.Concat(s.Parties.Where(p => !p.IsMainParty && p.LeaderHero != null).Select(p => p.LeaderHero)).Concat(s.Notables)
                .Where(CanBeKilled).Distinct().OrderByDescending(h => h.IsLord).ThenBy(h => h.Name.ToString()).ToList();
        }

        private static int DifficultyOf(Hero h) { return h.IsKingdomLeader ? 65 : h.IsClanLeader ? 58 : h.IsLord ? 52 : 38; }

        private void ChooseVictim()
        {
            Settlement here = Settlement.CurrentSettlement;
            List<Hero> victims = VictimsAt(here);
            if (victims.Count == 0) { Ui.Panel("Nobody worth it", "There is nobody of any importance asleep in " + here.Name + " tonight."); return; }
            Ui.Ask("Who dies tonight?", "They sleep behind thick doors, and they all think they are safe.", victims.Select(h =>
            {
                int d = DifficultyOf(h);
                string what = h.IsKingdomLeader ? "ruler" : h.IsClanLeader ? "head of the " + h.Clan.Name : h.IsLord ? "of the " + h.Clan?.Name : "notable";
                return new Choice(h.Name + ", " + what + " (" + Ledger.Current.Chance(here, d) + "%)", h.IsLord ? "Can be done in person or the quick way." : "The quick way only: they do not sleep in the keep.",
                    () => Ready(Make(JobKind.Assassinate, d, h)));
            }));
        }

        private void ChooseScapegoat()
        {
            Settlement here = Settlement.CurrentSettlement;
            Hero owner = here.OwnerClan?.Leader;
            if (owner == null) return;
            List<Hero> marks = Clan.All.Where(c => !c.IsEliminated && !c.IsBanditFaction && c != Clan.PlayerClan && c != here.OwnerClan).Select(c => c.Leader)
                .Where(h => h != null && h.IsAlive && h.IsLord && (h.HasMet || h.MapFaction == here.MapFaction || Ledger.Current.KnowsSecretOf(h)))
                .OrderByDescending(h => Ledger.Current.KnowsSecretOf(h)).ThenByDescending(h => h.MapFaction == here.MapFaction).ThenBy(h => h.Name.ToString()).Take(25).ToList();
            if (marks.Count == 0) { Ui.Panel("Nobody to blame", "You do not know anybody well enough to forge their hand."); return; }
            Ui.Ask("Whose hand will you forge?", "The letter will tell " + owner.Name + " exactly what this person thinks of them, and what they plan to do about it.", marks.Select(h =>
                new Choice(h.Name + " of the " + h.Clan.Name + (Ledger.Current.KnowsSecretOf(h) ? " (you know a secret)" : ""),
                    Ledger.Current.KnowsSecretOf(h) ? "There is enough truth in the letter to double the damage. Uses up the secret." : "Relation with " + owner.Name + " now: " + owner.GetRelation(h) + ".",
                    () => Ready(Make(JobKind.Plant, 30, h)))));
        }

        private void ChooseMischief()
        {
            Settlement here = Settlement.CurrentSettlement;
            Town town = here.Town;
            int garrison = town.GarrisonParty?.MemberRoster.TotalHealthyCount ?? 0;
            Action start(Mischief m, int difficulty) => () =>
            {
                NightJob job = Make(JobKind.Sabotage, difficulty);
                job.Mischief = m;
                Ready(job);
            };
            Ui.Ask("What will you ruin?", "The best time for this is a week before somebody brings an army.", new[]
            {
                new Choice("Burn the stores", "Half of the food goes up in smoke. Food now: " + (int)town.FoodStocks + ".", start(Mischief.Stores, 35), town.FoodStocks >= 5f),
                new Choice("Foul the garrison's well", "Uses poison. A quarter of the garrison falls ill. Fit men now: " + garrison + ".", start(Mischief.Well, 40), garrison >= 4 && Ledger.Current.Has(Gear.Poison) > 0),
                new Choice("Weaken the walls", "The next ram will be surprised how easy it is.", start(Mischief.Walls, 45), here.SettlementWallSectionHitPointsRatioList.Any(r => r > 0.5f)),
                new Choice("Set the men against their officers", "Loyalty and security fall.", start(Mischief.Mutiny, 35))
            });
        }

        private static string Plan(NightJob j)
        {
            switch (j.Kind)
            {
                case JobKind.Assassinate:
                    if (!j.Target.IsLord) return j.Target.Name + " locks the front door every night, and never the back.";
                    return j.Spot == Spot.Streets ? j.Target.Name + (j.Place.IsCastle ? " takes the air in the courtyard after dark, with no more company than the watch." : " walks home through the streets tonight, with no more company than the watch.")
                        : j.Spot == Spot.Hall ? j.Target.Name + " sits up late in the great hall after everybody else has gone to bed."
                        : j.Target.Name + " goes down to the vaults alone at night. Nobody has asked why.";
                case JobKind.Strongroom:
                    return j.Place.IsVillage ? "The tax collector sleeps in " + j.Place.Name + " tonight, and so does his bag. The militia keeps an eye on both."
                        : j.Spot == Spot.Streets ? "The steward of " + j.Place.Name + " carries the day's takings back to the keep after dark. He thinks nobody knows the way he goes."
                        : j.Spot == Spot.Hall ? "The steward of " + j.Place.Name + " does his accounts in the great hall tonight, with the keys on his belt."
                        : "The steward of " + j.Place.Name + " counts the coin in the vaults at night, because it is the only time nobody interrupts.";
                case JobKind.Eavesdrop:
                    return "Two men meet " + (j.Spot == Spot.Streets ? (j.Place.IsCastle ? "in a corner of the courtyard" : "on a street corner") : j.Spot == Spot.Hall ? "in the empty great hall" : j.Spot == Spot.Village ? "behind the barns" : "down in the vaults")
                        + " tonight, to say things they cannot say by day. You would like to hear them.";
                case JobKind.Plant:
                    return "A messenger " + (j.Spot == Spot.Streets ? "is waiting outside for his horse" : j.Spot == Spot.Hall ? "is waiting in the great hall" : "is spending the night in the vaults")
                        + " before the morning ride. His satchel has room for one more letter: a very stupid one, signed " + j.Target.Name + ".";
                default:
                    switch (j.Mischief)
                    {
                        case Mischief.Stores: return "Grain, oil, straw, and one watchman with a lamp. It almost does itself.";
                        case Mischief.Well: return "The garrison drinks from one well, and the lid is under lock. The watchman has the key, and you have a small bottle.";
                        case Mischief.Walls: return "There is an old mining tunnel under the wall, held up by oak and hope. You are bringing a saw.";
                        default: return "The pay chest is short this month. You know, because you are about to take the pay book and pin it to the barracks door.";
                    }
            }
        }

        // ---- Doing it

        private bool CanGoLive(MenuCallbackArgs args)
        {
            args.optionLeaveType = GameMenuOption.LeaveType.Mission;
            if (_job == null || _job.NoWayIn || !Settings.LiveMissions || (_job.Kind == JobKind.Assassinate && !_job.Target.IsLord)) return false;
            if (!Suitable(_job.Place) || NightPlaces.SceneOf(_job.Place, _job.Spot, out _) == null) return false;
            if (Hero.MainHero.IsWounded) Disable(args, "You are in no state to climb stairs, let alone walls.");
            else args.Tooltip = new TextObject("{=!}A stealth mission. Your Roguery makes you quieter, and your sneak attacks deadlier.");
            return true;
        }

        private bool CanGoQuick(MenuCallbackArgs args, int helps, string odds)
        {
            args.optionLeaveType = GameMenuOption.LeaveType.SneakIn;
            if (_job == null) return false;
            Ui.Set(odds, Ledger.Current.Chance(_job.Place, _job.Difficulty, helps).ToString());
            return true;
        }

        /// <summary>What it takes to start. False if the job is no longer possible.</summary>
        private bool Begin()
        {
            NightJob j = _job;
            if (j == null || Settlement.CurrentSettlement != j.Place) { GameMenu.SwitchToMenu(Menu); return false; }
            if ((j.Kind == JobKind.Assassinate && !CanBeKilled(j.Target)) || (j.Target != null && !j.Target.IsAlive))
            {
                Ui.Panel("Too late", j.Target.Name + " is beyond your reach now.");
                GameMenu.SwitchToMenu(Menu);
                return false;
            }
            if (CameOverWall && !Ledger.Current.Use(Gear.Rope))
            {
                Ui.Panel("No rope", "You reach for your rope and hook, and find only the bag.");
                GoBack();
                return false;
            }
            if (j.Kind == JobKind.Sabotage && j.Mischief == Mischief.Well && !Ledger.Current.Use(Gear.Poison))
            {
                Ui.Panel("No poison", "The bottle is empty.");
                GameMenu.SwitchToMenu(Menu);
                return false;
            }
            return true;
        }

        private void GoLive()
        {
            Ui.Try("starting a night job", () =>
            {
                string scene = NightPlaces.SceneOf(_job.Place, _job.Spot, out Location where);
                if (scene == null || !Begin()) return;
                _inMission = true;
                try { NightMission.Open(_job, scene, where); }
                catch { _inMission = false; throw; }
            });
        }

        private void GoQuick(int helps, bool poison = false)
        {
            Ui.Try("doing a night job", () =>
            {
                if (!Begin()) return;
                if (poison) Ledger.Current.Use(Gear.Poison);
                NightJob j = _job;
                j.Pockets.Clear();
                int chance = Ledger.Current.Chance(j.Place, j.Difficulty, helps);
                Variety.Maybe(j.Place, On.Night, chance, twist => Ui.Try("doing a night job", () => Roll(j, twist)), () =>
                {
                    Keep(2);
                    _outcome = Outcome.GaveUp;
                    _seen = false;
                    _over = true;
                    GameMenu.SwitchToMenu(AfterMenu);
                });
            });
        }

        private void Roll(NightJob j, Twist twist)
        {
            int chance = twist.Chance;
            if (twist.Bonus > 0f && twist.Bonus != 1f) j.Pockets.Add("share:" + (int)(twist.Bonus * 100f));
            float roll = MBRandom.RandomFloat * 100f;
            _seen = false;
            if (roll < chance) { _outcome = Outcome.Success; _seen = roll > chance - 8 && chance < 90; }   // a close thing: somebody saw a face
            else if (MBRandom.RandomFloat < 0.4f) _outcome = Outcome.Spoiled;
            else
            {
                Keep(14);
                string what = j.Kind == JobKind.Assassinate ? "outside " + j.Target.Name + "'s door with a knife" : j.Kind == JobKind.Strongroom ? (j.Place.IsVillage ? "with one hand in the tax collector's bag" : "with one arm in the strongroom")
                    : j.Kind == JobKind.Eavesdrop ? "with your ear against the wrong door" : j.Kind == JobKind.Plant ? "with a hand in the messenger's satchel" : "where no honest person has any business";
                string back = Back;
                Forget();                                        // however it ends, this job is over
                Trouble.Caught(j.Place, what, j.Severity, () => Depart(back), On.Night);
                return;
            }
            _over = true;
            GameMenu.SwitchToMenu(AfterMenu);
        }

        /// <summary>Called as a live job ends, whichever way it went.</summary>
        public void MissionOver(NightJob job, Outcome outcome, bool seen)
        {
            _inMission = false;
            _job = job;
            _outcome = outcome;
            _seen = seen;
            _over = true;
            if (Campaign.Current == null) return;
            Campaign.Current.GameMenuManager.NextLocation = null;
            Campaign.Current.GameMenuManager.PreviousLocation = null;
            if (Campaign.Current.CurrentMenuContext != null) GameMenu.SwitchToMenu(AfterMenu);
            else Campaign.Current.GameMenuManager.SetNextMenu(AfterMenu);
        }

        private string Aftermath(NightJob j)
        {
            switch (_outcome)
            {
                case Outcome.Success:
                    return "The job is done, and you are out. " + (_seen ? "But a guard who got a good look at your face is still alive." : "Nobody saw your face.");
                case Outcome.GaveUp: return "You called it off and left." + (_seen ? " A guard saw your face, so they will be watching for you." : " You can try again another night.");
                case Outcome.Spoiled: return "The job failed, but you got out without being caught. You have nothing to show for it.";
                case Outcome.Alarm: return "The alarm was raised, and you did not get out in time.";
                case Outcome.KnockedOut: return "They knocked you down. You wake up on straw with a splitting head.";
                default: return j.Spot != Spot.Vaults && !j.Place.IsVillage ? "That way in is locked tonight. There is another one, through the vaults." : "There is no way in tonight. You will have to do this the quick way, or not at all.";
            }
        }

        // ---- What comes of it

        private void Keep(int days) { if (_job != null) Ledger.Current.Hold(BusyKey + _job.Place.StringId, days); }

        private void Settle(bool takeHead)
        {
            NightJob j = _job;
            if (!_over || j == null) { GameMenu.SwitchToMenu(Back); return; }
            _over = false;
            Ui.Try("settling a night job", () =>
            {
                switch (_outcome)
                {
                    case Outcome.Success:
                        Keep(7);
                        bool seen = _seen;
                        List<string> told = Succeed(j, seen, takeHead);
                        Depart();
                        Ui.Panel(j.Title, told.ToArray());
                        return;
                    case Outcome.Spoiled:
                        Keep(5);
                        Ledger.Current.AddHeat(j.Place, 5f);
                        Ledger.Learn(60f);
                        Depart();
                        Leftovers(j);
                        return;
                    case Outcome.Alarm:
                    case Outcome.KnockedOut:
                        Keep(14);
                        Ledger.Current.AddHeat(j.Place, 20f * j.Severity);
                        Ledger.Learn(80f);
                        string how = _outcome == Outcome.Alarm ? "The alarm was raised, and they caught you." : "You were knocked out, and they caught you.";
                        float severity = j.Severity;
                        Settlement place = j.Place;
                        Forget();
                        Trouble.Jailed(place, how, severity);
                        return;
                    case Outcome.NoScene:
                        // Nothing happened, so nothing was used up. The vaults are the place that is known to work.
                        if (j.Spot != Spot.Vaults && !j.Place.IsVillage) j.Spot = Spot.Vaults;
                        else j.NoWayIn = true;
                        if (CameOverWall) Ledger.Current.Add(Gear.Rope, 1);
                        if (j.Kind == JobKind.Sabotage && j.Mischief == Mischief.Well) Ledger.Current.Add(Gear.Poison, 1);
                        _job = j;
                        GameMenu.SwitchToMenu(ReadyMenu);
                        return;
                    default:
                        Keep(j.Pockets.Count > 0 || _seen ? 5 : 1);
                        if (_seen) { Ledger.Current.AddHeat(j.Place, 10f); Trouble.Wanted(j.Place, j.Severity * 0.3f); }
                        Depart();
                        Leftovers(j);
                        return;
                }
            });
        }

        /// <summary>The job came to nothing, but the player's pockets are not empty.</summary>
        private static void Leftovers(NightJob j)
        {
            var told = new List<string>();
            Empty(j, told);
            if (told.Count > 0) Ui.Panel("Not a wasted night", told.ToArray());
        }

        /// <summary>Pays out what was picked up along the way.</summary>
        private static void Empty(NightJob j, List<string> told)
        {
            foreach (string code in j.Pockets)
            {
                string[] p = code.Split(':');
                int.TryParse(p.Length > 1 ? p[1] : "0", out int worth);
                switch (p[0])
                {
                    case "gold":
                        GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, worth, true);
                        told.Add("The merchant's purse held " + Ui.Gold(worth) + ".");
                        break;
                    case "loot":
                        Ledger.Current.AddLoot(worth);
                        told.Add("The silver cup is worth " + Ui.Gold(worth) + " to a fence.");
                        break;
                    case "papers":
                        Ledger.Current.Add(Gear.Papers, 1);
                        told.Add("You also have a sealed blank warrant: one more set of forged papers.");
                        break;
                    case "gossip":
                        Ledger.Current.Case(j.Place, 14);
                        told.Add("Thanks to the groom you know when the guard changes in " + j.Place.Name + ". Jobs here are easier for two weeks.");
                        break;
                    case "friend":
                        Ledger.Current.AddStanding(6);
                        told.Add("The thief you helped has told everybody. Your name in the underworld: +6.");
                        break;
                }
            }
            j.Pockets.Clear();
        }

        private List<string> Succeed(NightJob j, bool seen, bool takeHead)
        {
            Ledger l = Ledger.Current;
            Settlement place = j.Place;
            var told = new List<string>();
            float xp, heat;
            int standing;
            switch (j.Kind)
            {
                case JobKind.Assassinate: Kill(j, seen, takeHead, told); xp = 700f; heat = 35f; standing = 15; break;
                case JobKind.Strongroom: Rob(j, told); xp = 450f; heat = 25f; standing = 10; break;
                case JobKind.Eavesdrop: Overhear(j, told); xp = 300f; heat = 5f; standing = 5; break;
                case JobKind.Plant: Frame(j, seen, told); xp = 400f; heat = 10f; standing = 8; break;
                default: Ruin(j, told); xp = 400f; heat = 25f; standing = 8; break;
            }
            if (j.Kind == JobKind.Assassinate && j.Target.IsAlive)
            {
                l.AddHeat(place, heat);
                Ledger.Learn(100f);
                return told;
            }
            if (seen)
            {
                heat *= 1.5f;
                Trouble.Wanted(place, j.Severity);
                Hero owner = place.OwnerClan?.Leader;
                if (owner != null && owner.IsAlive && j.Kind != JobKind.Plant) ChangeRelationAction.ApplyPlayerRelation(owner, j.Kind == JobKind.Assassinate ? -20 : -10);
                told.Add("You were seen. " + place.Name + " knows your face, and so will its owner.");
            }
            else told.Add("Nobody knows it was you.");
            Empty(j, told);
            l.AddHeat(place, heat);
            Ledger.Learn(xp);
            ShepsRoguery.News.Report(j.News, place, j.Target);
            l.AddStanding(standing);
            return told;
        }

        private static void Kill(NightJob j, bool seen, bool takeHead, List<string> told)
        {
            Hero victim = j.Target;
            Clan family = victim.Clan;                           // read now: a clan may not outlive its last member
            IFaction realm = victim.MapFaction;
            string name = victim.Name.ToString();
            if (!victim.IsAlive) { told.Add(name + " was dead before you got there."); return; }
            bool head = takeHead && HeadsBridge.TakeHead(victim);
            if (victim.IsAlive) KillCharacterAction.ApplyByMurder(victim, seen ? Hero.MainHero : null, false);
            if (victim.IsAlive) { told.Add(name + " survived. The servants came in time."); return; }
            told.Add(name + " is dead." + (head ? " The head is in a sack, and the sack is in your baggage." : ""));
            if (family != null && family.Leader != null && family.Leader.IsAlive && !family.IsEliminated && family != Clan.PlayerClan)
            {
                if (seen)
                {
                    ChangeRelationAction.ApplyPlayerRelation(family.Leader, -60);
                    told.Add("The " + family.Name + " know who to hate for it.");
                    Hero ruler = realm is Kingdom k && k.Leader != family.Leader ? k.Leader : null;
                    if (ruler != null && ruler.IsAlive && ruler != Hero.MainHero) ChangeRelationAction.ApplyPlayerRelation(ruler, -25);
                }
                else if (Ledger.Roll(15))
                {
                    ChangeRelationAction.ApplyPlayerRelation(family.Leader, -10);
                    told.Add("The " + family.Name + " suspect you, but cannot prove anything.");
                }
            }
            else if (seen && victim.IsNotable)
            {
                foreach (Hero other in j.Place.Notables.Where(n => n != victim && n.IsAlive).ToList()) ChangeRelationAction.ApplyPlayerRelation(other, -8, true, false);
                told.Add("The other notables of " + j.Place.Name + " like you less for it.");
            }
        }

        private static void Rob(NightJob j, List<string> told)
        {
            float share = 1f;
            foreach (string code in j.Pockets) if (code.StartsWith("share:") && int.TryParse(code.Substring(6), out int percent)) share = percent / 100f;
            float worth = j.Place.IsVillage ? 700f + j.Place.Village.Hearth * 2f : 2000f + j.Place.Town.Prosperity * 1.2f;
            int loot = Ledger.Reward(worth * share * (0.7f + MBRandom.RandomFloat * 0.6f));
            if (j.Place.IsVillage)
            {
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, loot, true);
                told.Add("The tax money comes to " + Ui.Gold(loot) + ". The villagers have to pay it again next week, and they are not happy.");
                foreach (Hero n in j.Place.Notables.ToList()) ChangeRelationAction.ApplyPlayerRelation(n, -1, true, false);
                return;
            }
            Ledger.Current.AddLoot(loot);
            Hero owner = j.Place.OwnerClan?.Leader;
            int loss = owner == null || owner == Hero.MainHero ? 0 : Math.Min(owner.Gold / 2, loot / 2);
            if (loss > 0) GiveGoldAction.ApplyBetweenCharacters(owner, null, loss, true);
            told.Add("You got away with stolen goods worth " + Ui.Gold(loot) + ". A fence in a thieves' den will buy them.");
            if (Ledger.Roll(20))
            {
                Ledger.Current.Add(Gear.Papers, 1);
                told.Add("There was a sealed blank warrant in the chest too: one more set of forged papers.");
            }
        }

        private static void Overhear(NightJob j, List<string> told)
        {
            Ledger l = Ledger.Current;
            Town town = j.Place.Town;
            l.Case(j.Place, 21);
            int garrison = (town?.GarrisonParty?.MemberRoster.TotalManCount ?? 0) + (int)j.Place.Militia;
            told.Add("You learn when the guard changes and what the passwords are. For three weeks every job in " + j.Place.Name + " will be easier.");
            if (town == null) told.Add("Militia: " + garrison + ".");
            else told.Add("Men who can hold a spear: " + garrison + ". Food: " + (int)town.FoodStocks + ". Loyalty: " + (int)town.Loyalty + ". Security: " + (int)town.Security + ".");
            List<Hero> gossip = Clan.All.Where(c => !c.IsEliminated && !c.IsBanditFaction && c != Clan.PlayerClan && c.MapFaction == j.Place.MapFaction).Select(c => c.Leader)
                .Where(h => h != null && h.IsAlive && h.IsLord && !l.KnowsSecretOf(h)).ToList();
            if (gossip.Count > 0 && Ledger.Roll(75))
            {
                Hero about = gossip[MBRandom.RandomInt(gossip.Count)];
                l.LearnSecretOf(about);
                told.Add(Ui.One("They also spoke about " + about.Name + " and a debt that was paid with something other than money.", "One of them named " + about.Name + ", a child, and a village nobody visits any more.",
                    "It seems " + about.Name + " has been writing letters to the wrong side. Both men have read them.") + " You know a secret about " + about.Name + ".");
            }
            else told.Add("They named no names, so there is no secret to use this time.");
        }

        private static void Frame(NightJob j, bool seen, List<string> told)
        {
            Hero owner = j.Place.OwnerClan?.Leader;
            if (owner == null || !owner.IsAlive || !j.Target.IsAlive) { told.Add("The letter came too late to matter to anybody."); return; }
            if (seen)
            {
                ChangeRelationAction.ApplyPlayerRelation(owner, -15);
                ChangeRelationAction.ApplyPlayerRelation(j.Target, -20);
                told.Add("The forgery was discovered, because a guard described you. " + owner.Name + " and " + j.Target.Name + " are both angry with you now.");
                return;
            }
            bool secret = Ledger.Current.KnowsSecretOf(j.Target);
            int harm = secret ? 60 : 30;
            if (secret) Ledger.Current.SpendSecretOf(j.Target);
            ChangeRelationAction.ApplyRelationChangeBetweenHeroes(owner, j.Target, -harm, false);
            if (j.Target.Clan?.Kingdom != null && j.Target.Clan.Kingdom == j.Place.OwnerClan.Kingdom && j.Target.Clan.Influence > 0f)
                ChangeClanInfluenceAction.Apply(j.Target.Clan, -Math.Min(j.Target.Clan.Influence, secret ? 100f : 50f));
            told.Add(owner.Name + " believes every word of the letter. Relation between " + owner.Name + " and " + j.Target.Name + ": -" + harm + ".");
            if (secret) told.Add("The secret you put in it made all the difference. It is worth nothing now.");
        }

        private static void Ruin(NightJob j, List<string> told)
        {
            Town town = j.Place.Town;
            switch (j.Mischief)
            {
                case Mischief.Stores:
                    int food = (int)(town.FoodStocks / 2f);
                    town.FoodStocks = Math.Max(0f, town.FoodStocks - food);
                    told.Add("The stores burnt until morning. Food lost: " + food + ". Food left: " + (int)town.FoodStocks + ".");
                    break;
                case Mischief.Well:
                    int sick = (town.GarrisonParty?.MemberRoster.TotalHealthyCount ?? 0) / 4;
                    town.GarrisonParty?.MemberRoster.WoundNumberOfNonHeroTroopsRandomly(sick);
                    told.Add("The garrison drank from the well and fell ill. Garrison troops out of action: " + (town.GarrisonParty == null ? 0 : sick) + ".");
                    break;
                case Mischief.Walls:
                    for (int i = 0; i < j.Place.SettlementWallSectionHitPointsRatioList.Count; i++)
                        j.Place.SetWallSectionHitPointsRatioAtIndex(i, Math.Max(0.1f, j.Place.SettlementWallSectionHitPointsRatioList[i] - 0.35f));
                    told.Add("The walls of " + j.Place.Name + " have lost about a third of their strength, and nobody has noticed.");
                    break;
                default:
                    town.Loyalty -= 12f;
                    town.Security -= 15f;
                    told.Add("The barracks is in uproar over the missing pay. Loyalty: -12. Security: -15.");
                    break;
            }
        }

        // ---- Test scenarios

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("Night work: choose the place and the surprise", "Pick where the next live mission is played and what is different about it.", () => Stage(ChooseTest, true));
            yield return new Scenario("Night work: murder a lord here", "Brings a lord into this place, then offers the job. Your own towns are allowed.", () => Stage(() =>
            {
                Hero victim = VictimsAt(Settlement.CurrentSettlement).FirstOrDefault(h => h.IsLord) ?? BringLord(Settlement.CurrentSettlement);
                if (victim == null) { Ui.Log("No lord is free to come here right now. Wait a day and try again."); return; }
                Ready(Make(JobKind.Assassinate, DifficultyOf(victim), victim));
            }));
            yield return new Scenario("Night work: rob the strongroom here", "Find the steward and take the keys.", () => Stage(() => Ready(Make(JobKind.Strongroom, 40)), true));
            yield return new Scenario("Night work: eavesdrop here", "Find the two men talking. Stay near, but not too near.", () => Stage(() => Ready(Make(JobKind.Eavesdrop, 20)), true));
            yield return new Scenario("Night work: plant a letter here", "Pick somebody to ruin, then find the messenger.", () => Stage(ChooseScapegoat));
            yield return new Scenario("Night work: sabotage here", "Poison is added to your gear so that every choice is open.", () => Stage(() =>
            {
                Ledger.Current.Add(Gear.Poison, 2);
                ChooseMischief();
            }));
            yield return new Scenario("Night work: try the wall", "Gives you three ropes. Then go to a hostile town or castle at night and look for the rope option outside.", () =>
            {
                Ledger.Current.Add(Gear.Rope, 3);
                Ui.Log("Ropes: " + Ledger.Current.Has(Gear.Rope) + ". Now visit a hostile town or castle at night.");
            });
        }

        private void ChooseTest()
        {
            Settlement here = Settlement.CurrentSettlement;
            List<Spot> spots = here.IsVillage ? new List<Spot> { Spot.Village } : new List<Spot> { Spot.Streets, Spot.Hall, Spot.Vaults };
            Ui.Ask("Where?", "", spots.Select(spot => new Choice(spot == Spot.Streets && here.IsCastle ? "The courtyard" : spot == Spot.Hall ? "The great hall" : spot == Spot.Streets ? "The streets" : spot == Spot.Village ? "The village" : "The vaults", "", () =>
                Ui.Ask("What is different tonight?", "", Enum.GetValues(typeof(Surprise)).Cast<Surprise>().Select(what => new Choice(what.ToString(), "", () =>
                {
                    NightJob job = Make(JobKind.Strongroom, 40);
                    job.Spot = spot;
                    NightSurprises.Forced = what;
                    Ready(job);
                }))), NightPlaces.SceneOf(here, spot, out _) != null)));
        }

        private void Stage(Action job, bool villages = false)
        {
            Settlement here = Settlement.CurrentSettlement;
            _saved = "";
            if (!Suitable(here)) { Ui.Log("This one needs a town, castle or village that is not under attack."); return; }
            if (here.IsVillage && !villages) { Ui.Log("This one needs a town or castle."); return; }
            if (Hero.MainHero.IsWounded) Hero.MainHero.Heal(Hero.MainHero.MaxHitPoints);
            Ledger.Current.Drop(BusyKey + here.StringId);
            Forget();
            _back = here.IsVillage ? "village" : here.IsCastle ? "castle" : "town";
            job();
        }

        /// <summary>An ordinary lord with no party of his own. Never a clan head, so no clan or realm falls apart.</summary>
        private static Hero BringLord(Settlement here)
        {
            Hero lord = Hero.AllAliveHeroes.FirstOrDefault(h => h.IsLord && h.IsActive && CanBeKilled(h) && !h.IsClanLeader && h.PartyBelongedTo == null && h.GovernorOf == null
                                                                && h.Age >= 18f && h.Clan != null && !h.Clan.IsBanditFaction && h.CurrentSettlement != here);
            if (lord == null) return null;
            if (lord.CurrentSettlement != null) LeaveSettlementAction.ApplyForCharacterOnly(lord);
            EnterSettlementAction.ApplyForCharacterOnly(lord, here);
            return lord;
        }
    }
}
