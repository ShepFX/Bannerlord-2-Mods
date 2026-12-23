using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;

namespace ShepsRoguery
{
    /// <summary>
    /// Ready-made situations for trying the mod out. Off unless TestScenarios is true in settings.xml.
    /// Everything here really happens to the campaign. Each part of the mod brings its own situations.
    /// </summary>
    public class ScenarioBehavior : CampaignBehaviorBase
    {
        private readonly List<IHasScenarios> _parts;

        public ScenarioBehavior(IEnumerable<CampaignBehaviorBase> behaviors) { _parts = behaviors.OfType<IHasScenarios>().ToList(); }

        public override void RegisterEvents() { CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus); }
        public override void SyncData(IDataStore store) { }

        private void AddMenus(CampaignGameStarter s)
        {
            foreach (string menu in new[] { "town", "castle", "village" })
            {
                s.AddGameMenuOption(menu, "sr_test_" + menu, "Shep's Roguery: test scenarios", args =>
                {
                    args.optionLeaveType = GameMenuOption.LeaveType.Manage;
                    return Settings.TestScenarios && Settlement.CurrentSettlement != null;
                }, args => Choose(), false, 0);
            }
        }

        private void Choose()
        {
            Ui.Ask("Shep's Roguery: test scenarios", "Use a spare save! These really change your campaign.",
                Own().Concat(_parts.SelectMany(p => p.Scenarios())).Select(x => new Choice(x.Title, x.Hint, x.Run)));
        }

        private static IEnumerable<Scenario> Own()
        {
            Ledger l = Ledger.Current;
            Settlement here = Settlement.CurrentSettlement;
            yield return new Scenario("Starter kit: 10 of every tool, 50,000 denars, Roguery 150", "Enough to try everything.", () =>
            {
                foreach (Gear g in Enum.GetValues(typeof(Gear))) l.Add(g, 10);
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, 50000);
                Hero.MainHero.HeroDeveloper.SetInitialSkillLevel(DefaultSkills.Roguery, Math.Max(150, Ledger.Roguery));
                Ui.Log("Roguery is now " + Ledger.Roguery + ".");
            });
            yield return new Scenario("Raise the heat here", "The place starts hunting for you.", () => { l.AddHeat(here, 80f); Ui.Log(here.Name + " is " + Rules.HeatWord(l.Heat(here)) + "."); });
            yield return new Scenario("Cool everything down", "No heat here and no crime rating anywhere.", () =>
            {
                l.AddHeat(here, -100f);
                foreach (Kingdom k in Kingdom.All.Where(k => k.MainHeroCrimeRating > 0f)) ChangeCrimeRatingAction.Apply(k, -k.MainHeroCrimeRating, false);
            });
            yield return new Scenario("Get caught (a purse)", "Try each way out.", () => Trouble.Caught(here, "with your hand in a merchant's purse", 0.5f));
            yield return new Scenario("Get caught (a murder)", "The same, but serious.", () => Trouble.Caught(here, "standing over a body", 2f));
        }
    }
}
