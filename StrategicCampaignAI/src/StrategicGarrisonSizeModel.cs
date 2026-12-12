using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameComponents;
using TaleWorlds.CampaignSystem.Naval;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace StrategicCampaignAI;

/// <summary>
/// Encourages AI lords to leave more troops behind in a fief that is genuinely
/// in danger.
///
/// Bannerlord v1.5 moved the "how many troops should a lord leave here" decision
/// out of SettlementGarrisonModel and into the game's own garrison behaviour,
/// which tops a garrison up towards its size limit when a lord passes through.
/// So instead of answering that question directly, this raises the garrison
/// size limit of a weak fief while enemy lords are close or it is under siege;
/// the game then leaves the extra troops itself. Lords still keep the party size
/// the game wants for them, and no roster is ever touched by the mod.
///
/// The mod's first version mutated rosters directly and was the cause of a hard
/// crash 15-21 days into a campaign; that approach stays gone.
/// </summary>
public sealed class StrategicGarrisonSizeModel : PartySizeLimitModel, IWrappingModel
{
    public string WrappedModelName => BaseModel?.GetType().Name ?? "none";

    // Wraps the model registered before ours (War Sails' rules, when present) instead of replacing it.
    // Everything not adjusted below passes straight through.
    private PartySizeLimitModel? _fallback;
    private PartySizeLimitModel Base => BaseModel ?? (_fallback ??= new DefaultPartySizeLimitModel());

    private static readonly TextObject BonusText = new("{=sca_garrison_threat}Fief under threat");

    public override ExplainedNumber GetPartyMemberSizeLimit(PartyBase party, bool isCurrentlyAtSea, bool includeDescriptions = false) =>
        Base.GetPartyMemberSizeLimit(party, isCurrentlyAtSea, includeDescriptions);
    public override ExplainedNumber GetPartyPrisonerSizeLimit(PartyBase party, bool includeDescriptions = false) =>
        Base.GetPartyPrisonerSizeLimit(party, includeDescriptions);
    public override int GetClanTierPartySizeEffectForHero(Hero hero) => Base.GetClanTierPartySizeEffectForHero(hero);
    public override int GetNextClanTierPartySizeEffectChangeForHero(Hero hero) => Base.GetNextClanTierPartySizeEffectChangeForHero(hero);
    public override int GetAssumedPartySizeForLordParty(Hero leaderHero, IFaction partyMapFaction, Clan actualClan) =>
        Base.GetAssumedPartySizeForLordParty(leaderHero, partyMapFaction, actualClan);
    public override int MinimumNumberOfVillagersAtVillagerParty => Base.MinimumNumberOfVillagersAtVillagerParty;
    public override int GetIdealVillagerPartySize(Village village) => Base.GetIdealVillagerPartySize(village);
    public override TroopRoster FindAppropriateInitialRosterForMobileParty(MobileParty party, PartyTemplateObject partyTemplate) =>
        Base.FindAppropriateInitialRosterForMobileParty(party, partyTemplate);
    public override List<Ship> FindAppropriateInitialShipsForMobileParty(MobileParty party, PartyTemplateObject partyTemplate) =>
        Base.FindAppropriateInitialShipsForMobileParty(party, partyTemplate);

    public override ExplainedNumber CalculateGarrisonPartySizeLimit(Settlement settlement, bool includeDescriptions = false)
    {
        ExplainedNumber result = Base.CalculateGarrisonPartySizeLimit(settlement, includeDescriptions);

        if (!StrategicAiTuning.EnableGarrisonReinforcement)
        {
            return result;
        }

        try
        {
            // The player decides what happens in their own fiefs.
            if (settlement == null ||
                settlement.OwnerClan == null ||
                settlement.OwnerClan == Clan.PlayerClan ||
                settlement.MapFaction == null ||
                !StrategicAiHelpers.IsFortification(settlement) ||
                !StrategicAiHelpers.IsLowGarrisonFortification(settlement))
            {
                return result;
            }

            // Only reinforce somewhere actually under threat, not every weak fief.
            float threat = StrategicAiHelpers.NearbyMajorEnemyLordStrength(
                settlement,
                settlement.MapFaction,
                StrategicAiTuning.ThreatenedFortificationRadius);

            if (threat <= 1f && !settlement.IsUnderSiege)
            {
                return result;
            }

            result.Add(StrategicAiTuning.GarrisonReinforcementBonus, BonusText);
        }
        catch (Exception)
        {
            // Any doubt, defer to vanilla.
        }

        return result;
    }
}
