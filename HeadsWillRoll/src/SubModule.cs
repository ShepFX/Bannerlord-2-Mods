using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace HeadsWillRoll
{
    public class SubModule : MBSubModuleBase
    {
        public const string ModuleId = "HeadsWillRoll";

        protected override void OnGameStart(Game game, IGameStarter gameStarterObject)
        {
            base.OnGameStart(game, gameStarterObject);
            if (!(game.GameType is Campaign) || !(gameStarterObject is CampaignGameStarter starter)) return;

            Settings.Load();
            var knowledge = new KnowledgeBehavior();
            var wars = new PendingWars();
            var heads = new SeveredHeadBehavior(knowledge, wars);
            var spikes = new SpikeBehavior(heads, knowledge);
            // Swap the game's execution behaviour for one that asks "who saw it?" first.
            starter.RemoveBehaviors<ExecutionCampaignBehavior>();
            starter.AddBehavior(new WitnessedExecutionBehavior(heads, knowledge));
            starter.AddBehavior(knowledge);
            starter.AddBehavior(heads);
            starter.AddBehavior(heads.Bounties);
            starter.AddBehavior(spikes);
            starter.AddBehavior(new ScenarioBehavior(heads, knowledge));
            starter.AddModel<SettlementLoyaltyModel>(new SpikeLoyaltyModel(spikes));
            starter.AddModel<SettlementSecurityModel>(new SpikeSecurityModel(spikes));
        }
    }
}
