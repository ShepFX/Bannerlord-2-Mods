using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>What happens when the player is caught in the act.</summary>
    public static class Trouble
    {
        /// <param name="what">Completes "You are caught ...", for example "with your hand in a merchant's purse". Who it was comes after it.</param>
        /// <param name="severity">0.5 a scuffle over a purse, 1 a burglary, 2 a murder.</param>
        /// <param name="afterwards">Runs once the player has got away. Not after an arrest, since that ends somewhere else. May be null.</param>
        /// <param name="job">What the player was doing, so that somebody fitting turns up.</param>
        public static void Caught(Settlement place, string what, float severity, Action afterwards = null, On job = 0)
        {
            Ledger l = Ledger.Current;
            l.Count("caught");
            l.AddHeat(place, 15f * severity);
            Catcher who = Catchers.Pick(place, severity, job);
            SkillObject weapon = Hero.MainHero.GetSkillValue(DefaultSkills.TwoHanded) > Hero.MainHero.GetSkillValue(DefaultSkills.OneHanded) ? DefaultSkills.TwoHanded : DefaultSkills.OneHanded;
            int bribe = Math.Max(20, (int)(Rules.BribePrice(l.Heat(place), Clan.PlayerClan.Tier, severity) * who.Price));
            int run = Clamp(35 + Hero.MainHero.GetSkillValue(DefaultSkills.Athletics) / 5 + Ledger.Roguery / 10 - (int)(10 * severity) + who.Run);
            int fight = Clamp(25 + Hero.MainHero.GetSkillValue(weapon) / 4 - (int)(10 * severity) + who.Fight);
            int talk = Clamp(15 + Hero.MainHero.GetSkillValue(DefaultSkills.Charm) / 4 + l.Rank * 3 - (int)(15 * severity) + who.Talk);
            var choices = new List<Choice>
            {
                new Choice(who.PayLabel + " (" + Ui.Gold(bribe) + ")", Hero.MainHero.Gold >= bribe ? "Always works." : "You do not have enough money.", () =>
                {
                    GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, bribe);
                    Away(place, "You paid " + Ui.Gold(bribe) + ", and you are free to go.", who.Paid, severity * 0.2f, afterwards);
                }, Hero.MainHero.Gold >= bribe),
                l.Has(Gear.Papers) > 0 && who.Reads ? new Choice("Show your forged papers (80%)", "Uses up one set of forged papers.", () =>
                {
                    l.Use(Gear.Papers);
                    if (Ledger.Roll(80)) Away(place, "They believe your papers and let you go.", "You even get an apology.", 0f, afterwards);
                    else Jailed(place, "They do not believe your papers.", severity, "The seal is upside down.");
                }) : null,
                new Choice("Talk your way out (" + talk + "%)", "Charm, and your name in the underworld.", () =>
                {
                    bool ok = Ledger.Roll(talk);
                    Hero.MainHero.AddSkillXp(DefaultSkills.Charm, ok ? 80f : 30f);
                    if (ok) Away(place, "You talked your way out.", who.Talked, severity * 0.3f, afterwards);
                    else Jailed(place, "Nobody believes you.", severity, who.NotTalked);
                }),
                new Choice("Run (" + run + "%)", "Athletics and Roguery.", () =>
                {
                    bool ok = Ledger.Roll(run);
                    Hero.MainHero.AddSkillXp(DefaultSkills.Athletics, ok ? 80f : 30f);
                    if (ok) Away(place, "You ran, and you got away.", place.IsVillage ? Ui.One("Over a fence, through a stream, and gone.", "They give up at the edge of the woods.") : Ui.One("Over a wall, through somebody's washing, and gone.", "You lose them behind the tanners' yard."), severity, afterwards);
                    else Jailed(place, "You ran, but they caught you.", severity, place.IsVillage ? "The field was wetter than it looked." : "The alley you chose ends in a wall.");
                }),
                new Choice("Fight (" + fight + "%)", weapon.Name + ". You will be hurt whether you win or lose, and it is a serious crime.", () =>
                {
                    bool ok = Ledger.Roll(fight);
                    Hero.MainHero.HitPoints = Math.Max(1, Hero.MainHero.HitPoints - 25);
                    Hero.MainHero.AddSkillXp(weapon, ok ? 100f : 40f);
                    if (ok) Away(place, "You fought your way out. You are hurt.", "", severity * 1.5f + 0.5f, afterwards);
                    else Jailed(place, "You lost the fight. You are hurt.", severity + 0.5f);
                }),
                new Choice("Give yourself up", place.MapFaction == Hero.MainHero.MapFaction ? "Your own realm will fine you and throw you out." : "You go to the dungeon.", () => Jailed(place, "You gave yourself up.", severity * 0.7f))
            };
            Choice special = who.Special?.Invoke(new Catch { Place = place, Free = (how, remark) => Away(place, how, remark, severity * 0.1f, afterwards) });
            if (special != null) choices.Insert(0, special);
            Ui.Ask("Caught!", "You are caught " + what + ". " + (who.Who == null ? who.Text : who.Who(place)), choices, false);
        }

        private static int Clamp(int chance) { return Math.Max(5, Math.Min(90, chance + Settings.OddsBonus)); }

        private static void Away(Settlement place, string how, string remark, float crime, Action afterwards)
        {
            Wanted(place, crime);
            Ui.Panel("You got away", afterwards, how, remark, place.Name + " will be more alert for a while.");
        }

        /// <summary>The owner's realm holds this against the player.</summary>
        public static void Wanted(Settlement place, float severity)
        {
            IFaction f = place?.MapFaction;
            if (f != null && severity > 0f && f != Clan.PlayerClan.MapFaction && !f.IsAtWarWith(Clan.PlayerClan.MapFaction)) ChangeCrimeRatingAction.Apply(f, 10f * severity);
            else if (f != null && severity > 0f && f == Clan.PlayerClan.MapFaction && place.OwnerClan != Clan.PlayerClan && place.OwnerClan?.Leader != null)
                ChangeRelationAction.ApplyPlayerRelation(place.OwnerClan.Leader, -(int)Math.Ceiling(3f * severity));
        }

        private static TaleWorlds.Localization.TextObject DungeonOf(Settlement place) { return place.IsVillage ? place.Village.Bound.Name : place.Name; }

        /// <param name="how">What went wrong, as a full sentence. A remark is optional.</param>
        public static void Jailed(Settlement place, string how, float severity, string remark = "")
        {
            Ledger.Current.Count("jailed");
            Wanted(place, severity);
            int lost = Math.Min(Ledger.Current.Loot, 100000);
            Ledger.Current.AddLoot(-lost);
            if (place.MapFaction != null && place.MapFaction == Hero.MainHero.MapFaction) { Disgraced(place, severity, lost, how, remark); return; }
            Ui.Panel("The dungeon", () => LockUp(place), how + " They throw you into the dungeon of " + DungeonOf(place) + ".",
                lost > 0 ? "You lost all your stolen goods: " + Ui.Gold(lost) + " worth." : "", remark);
        }

        /// <summary>The same steps the game takes when a prison break fails.</summary>
        private static void LockUp(Settlement place)
        {
            if (Hero.MainHero.IsPrisoner) return;
            PartyBase jail = place.IsVillage ? place.Village.Bound.Party : place.Party;
            IFaction theirs = jail.MapFaction, ours = Hero.MainHero.MapFaction;
            if (Settlement.CurrentSettlement != null) PlayerEncounter.LeaveSettlement();
            if (PlayerEncounter.Current != null) PlayerEncounter.Finish();
            // The game lets go of a petty criminal within the hour. Above a rating of 30 he stays until it has worn off, and
            // below 60 it does not come to war over him.
            if (theirs != null && theirs != ours && !theirs.IsAtWarWith(ours) && theirs.MainHeroCrimeRating < 36f)
                ChangeCrimeRatingAction.Apply(theirs, 36f - theirs.MainHeroCrimeRating, false);
            TakePrisonerAction.Apply(jail, Hero.MainHero);
        }

        /// <summary>A realm does not keep one of its own nobles in irons. It is embarrassing, and it costs.</summary>
        private static void Disgraced(Settlement place, float severity, int lost, string how, string remark)
        {
            int fine = Math.Min(Hero.MainHero.Gold, (int)(1500f * Math.Max(0.5f, severity)));
            float influence = Math.Min(Math.Max(0f, Clan.PlayerClan.Influence), 20f * severity);
            GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, fine);
            if (influence > 0f) ChangeClanInfluenceAction.Apply(Clan.PlayerClan, -influence);
            Ui.Panel("One of their own", () =>
            {
                if (Settlement.CurrentSettlement != null) PlayerEncounter.LeaveSettlement();
                if (PlayerEncounter.Current != null) PlayerEncounter.Finish();
            }, how + " They take you to the dungeon of " + DungeonOf(place) + ", but you belong to the same realm, so they only fine you and throw you out.",
                "Fine: " + Ui.Gold(fine) + "." + (influence >= 1f ? " Influence: -" + (int)influence + "." : "") + (lost > 0 ? " You also lost all your stolen goods: " + Ui.Gold(lost) + " worth." : ""), remark);
        }
    }
}
