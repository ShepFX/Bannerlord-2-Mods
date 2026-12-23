using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;

namespace HeadsWillRoll
{
    /// <summary>Whatever SettlementLoyaltyModel is active, plus the effect of a head on the walls.</summary>
    public class SpikeLoyaltyModel : SettlementLoyaltyModel
    {
        private readonly SpikeBehavior _spikes;
        public SpikeLoyaltyModel(SpikeBehavior spikes) { _spikes = spikes; }

        public override ExplainedNumber CalculateLoyaltyChange(Town town, bool includeDescriptions = false)
        {
            ExplainedNumber result = BaseModel.CalculateLoyaltyChange(town, includeDescriptions);
            if (_spikes.IsSpiked(town.Settlement)) result.Add(Settings.SpikeLoyalty, SpikeBehavior.EffectName);
            return result;
        }

        public override int SettlementLoyaltyChangeDueToSecurityThreshold => BaseModel.SettlementLoyaltyChangeDueToSecurityThreshold;
        public override int MaximumLoyaltyInSettlement => BaseModel.MaximumLoyaltyInSettlement;
        public override int LoyaltyDriftMedium => BaseModel.LoyaltyDriftMedium;
        public override float HighLoyaltyProsperityEffect => BaseModel.HighLoyaltyProsperityEffect;
        public override int LowLoyaltyProsperityEffect => BaseModel.LowLoyaltyProsperityEffect;
        public override int MilitiaBoostPercentage => BaseModel.MilitiaBoostPercentage;
        public override float HighSecurityLoyaltyEffect => BaseModel.HighSecurityLoyaltyEffect;
        public override float LowSecurityLoyaltyEffect => BaseModel.LowSecurityLoyaltyEffect;
        public override float SettlementOwnerDifferentCultureLoyaltyEffect => BaseModel.SettlementOwnerDifferentCultureLoyaltyEffect;
        public override int ThresholdForTaxBoost => BaseModel.ThresholdForTaxBoost;
        public override int RebellionStartLoyaltyThreshold => BaseModel.RebellionStartLoyaltyThreshold;
        public override int ThresholdForTaxCorruption => BaseModel.ThresholdForTaxCorruption;
        public override int ThresholdForHigherTaxCorruption => BaseModel.ThresholdForHigherTaxCorruption;
        public override int ThresholdForProsperityBoost => BaseModel.ThresholdForProsperityBoost;
        public override int ThresholdForProsperityPenalty => BaseModel.ThresholdForProsperityPenalty;
        public override int AdditionalStarvationPenaltyStartDay => BaseModel.AdditionalStarvationPenaltyStartDay;
        public override int AdditionalStarvationLoyaltyEffect => BaseModel.AdditionalStarvationLoyaltyEffect;
        public override int RebelliousStateStartLoyaltyThreshold => BaseModel.RebelliousStateStartLoyaltyThreshold;
        public override int LoyaltyBoostAfterRebellionStartValue => BaseModel.LoyaltyBoostAfterRebellionStartValue;
        public override float ThresholdForNotableRelationBonus => BaseModel.ThresholdForNotableRelationBonus;
        public override int DailyNotableRelationBonus => BaseModel.DailyNotableRelationBonus;
        public override void CalculateGoldGainDueToHighLoyalty(Town town, ref ExplainedNumber explainedNumber) => BaseModel.CalculateGoldGainDueToHighLoyalty(town, ref explainedNumber);
        public override void CalculateGoldCutDueToLowLoyalty(Town town, ref ExplainedNumber explainedNumber) => BaseModel.CalculateGoldCutDueToLowLoyalty(town, ref explainedNumber);
    }

    /// <summary>Whatever SettlementSecurityModel is active, plus the effect of a head on the walls.</summary>
    public class SpikeSecurityModel : SettlementSecurityModel
    {
        private readonly SpikeBehavior _spikes;
        public SpikeSecurityModel(SpikeBehavior spikes) { _spikes = spikes; }

        public override ExplainedNumber CalculateSecurityChange(Town town, bool includeDescriptions = false)
        {
            ExplainedNumber result = BaseModel.CalculateSecurityChange(town, includeDescriptions);
            if (_spikes.IsSpiked(town.Settlement)) result.Add(Settings.SpikeSecurity, SpikeBehavior.EffectName);
            return result;
        }

        public override int MaximumSecurityInSettlement => BaseModel.MaximumSecurityInSettlement;
        public override int SecurityDriftMedium => BaseModel.SecurityDriftMedium;
        public override float MapEventSecurityEffectRadius => BaseModel.MapEventSecurityEffectRadius;
        public override float HideoutClearedSecurityEffectRadius => BaseModel.HideoutClearedSecurityEffectRadius;
        public override int HideoutClearedSecurityGain => BaseModel.HideoutClearedSecurityGain;
        public override int ThresholdForTaxCorruption => BaseModel.ThresholdForTaxCorruption;
        public override int ThresholdForHigherTaxCorruption => BaseModel.ThresholdForHigherTaxCorruption;
        public override int ThresholdForTaxBoost => BaseModel.ThresholdForTaxBoost;
        public override int SettlementTaxBoostPercentage => BaseModel.SettlementTaxBoostPercentage;
        public override int SettlementTaxPenaltyPercentage => BaseModel.SettlementTaxPenaltyPercentage;
        public override int ThresholdForNotableRelationBonus => BaseModel.ThresholdForNotableRelationBonus;
        public override int ThresholdForNotableRelationPenalty => BaseModel.ThresholdForNotableRelationPenalty;
        public override int DailyNotableRelationBonus => BaseModel.DailyNotableRelationBonus;
        public override int DailyNotableRelationPenalty => BaseModel.DailyNotableRelationPenalty;
        public override int DailyNotablePowerBonus => BaseModel.DailyNotablePowerBonus;
        public override int DailyNotablePowerPenalty => BaseModel.DailyNotablePowerPenalty;
        public override float GetLootedNearbyPartySecurityEffect(Town town, float sumOfAttackedPartyStrengths) => BaseModel.GetLootedNearbyPartySecurityEffect(town, sumOfAttackedPartyStrengths);
        public override float GetNearbyBanditPartyDefeatedSecurityEffect(Town town, float sumOfAttackedPartyStrengths) => BaseModel.GetNearbyBanditPartyDefeatedSecurityEffect(town, sumOfAttackedPartyStrengths);
        public override void CalculateGoldGainDueToHighSecurity(Town town, ref ExplainedNumber explainedNumber) => BaseModel.CalculateGoldGainDueToHighSecurity(town, ref explainedNumber);
        public override void CalculateGoldCutDueToLowSecurity(Town town, ref ExplainedNumber explainedNumber) => BaseModel.CalculateGoldCutDueToLowSecurity(town, ref explainedNumber);
    }
}
