using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace ShepsRoguery
{
    public class SubModule : MBSubModuleBase
    {
        public const string ModuleId = "ShepsRoguery";

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            if (!(game.GameType is Campaign) || !(gameStarterObject is CampaignGameStarter starter)) return;

            Settings.Load();
            News.Reset();
            var ledger = new Ledger();                     // first: everything else asks it questions
            var contracts = new ContractsBehavior();
            var smuggling = new SmugglingBehavior(contracts);
            var informants = new InformantBehavior();
            var parts = new List<CampaignBehaviorBase>
            {
                ledger, contracts, smuggling, informants, new BountyHuntersBehavior(), new DenBehavior(contracts, smuggling, informants),
                new NightWorkBehavior(), new StreetBehavior(), new RoadEventsBehavior(), new TalkBehavior()
            };
            foreach (CampaignBehaviorBase part in parts) starter.AddBehavior(part);
            starter.AddBehavior(new ScenarioBehavior(parts));
        }

        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            Shop.Tick();
        }
    }
}
