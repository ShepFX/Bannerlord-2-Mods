using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace HeadsWillRoll
{
    public class Spike
    {
        public string SettlementId = "", Name = "", FactionId = "";
        public int LastDay;

        public string Write() { return SettlementId + "|" + Name.Replace("|", " ") + "|" + FactionId + "|" + LastDay; }

        public static Spike Read(string line)
        {
            string[] p = (line ?? "").Split('|');
            return p.Length < 4 || !int.TryParse(p[3], out int day) ? null : new Spike { SettlementId = p[0], Name = p[1], FactionId = p[2], LastDay = day };
        }
    }

    /// <summary>Heads on the walls of the player's own towns and castles. Loyalty and security are in SpikeModels.cs.</summary>
    public class SpikeBehavior : CampaignBehaviorBase
    {
        private const float Range = 12f;
        private readonly SeveredHeadBehavior _heads;
        private readonly KnowledgeBehavior _knowledge;
        private List<Spike> _spikes = new List<Spike>();

        public SpikeBehavior(SeveredHeadBehavior heads, KnowledgeBehavior knowledge)
        {
            _heads = heads;
            _knowledge = knowledge;
        }

        public static TextObject EffectName { get { return new TextObject("{=hwr_spike_effect}Head on the walls"); } }

        public Spike At(Settlement s) { return s == null ? null : _spikes.FirstOrDefault(x => x.SettlementId == s.StringId); }
        public bool IsSpiked(Settlement s) { return _spikes.Count > 0 && At(s) != null; }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddMenus);
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, DailyTick);
            CampaignEvents.OnSettlementOwnerChangedEvent.AddNonSerializedListener(this, OnOwnerChanged);
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = _spikes.Select(x => x.Write()).ToList();
            store.SyncData("hwr_spikes", ref lines);
            _spikes = (lines ?? new List<string>()).Select(Spike.Read).Where(x => x != null).ToList();
        }

        private void AddMenus(CampaignGameStarter s)
        {
            foreach (string menu in new[] { "town", "castle" })
            {
                s.AddGameMenuOption(menu, "hwr_spike_" + menu, "{=hwr_spike}Mount a head on the walls", CanMount, args => ChooseHead(), false, 4);
            }
        }

        private bool CanMount(MenuCallbackArgs args)
        {
            Settlement here = Settlement.CurrentSettlement;
            if (here == null || !here.IsFortification || here.OwnerClan != Clan.PlayerClan) return false;
            Spike spike = At(here);
            if (spike == null && !_heads.Carried.Any()) return false;
            args.optionLeaveType = GameMenuOption.LeaveType.Manage;
            if (spike != null)
            {
                args.IsEnabled = false;
                args.Tooltip = new TextObject("{=hwr_spike_taken}The head of {VICTIM} is on display. Days left: {DAYS}.");
                args.Tooltip.SetTextVariable("VICTIM", spike.Name);
                args.Tooltip.SetTextVariable("DAYS", Math.Max(0, spike.LastDay - KnowledgeBehavior.Today));
            }
            return true;
        }

        private void ChooseHead()
        {
            Settlement here = Settlement.CurrentSettlement;
            List<InquiryElement> options = _heads.Carried.Select(h => new InquiryElement(h, h.Name, null)).ToList();
            MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(
                new TextObject("{=hwr_spike}Mount a head on the walls").ToString(),
                new TextObject("{=hwr_spike_about}The town will be safer but less loyal, and enemies near the walls will lose heart. Everyone will know whose work it was: the victim's family will start a blood feud.").ToString(),
                options, true, 1, 1,
                new TextObject("{=hwr_spike_yes}Mount it").ToString(), new TextObject("{=hwr_spike_no}Not now").ToString(),
                chosen => Mount(here, chosen.FirstOrDefault()?.Identifier as HeadRecord), null), true);
        }

        public void Mount(Settlement here, HeadRecord head)
        {
            if (here == null || head == null || IsSpiked(here) || !_heads.Carried.Contains(head)) return;
            try
            {
                _heads.Discard(head);
                _spikes.Add(new Spike { SettlementId = here.StringId, Name = head.Name, FactionId = head.FactionId, LastDay = KnowledgeBehavior.Today + Settings.SpikeDays });
                _knowledge.MakePublic(head.HeroId);
                WitnessedExecutionBehavior.StartFeud(PendingWars.Find<Clan>(head.ClanId), Hero.Find(head.HeroId));
                var text = new TextObject("{=hwr_spike_done}The head of {VICTIM} now looks out over {SETTLEMENT}.");
                text.SetTextVariable("VICTIM", head.Name);
                text.SetTextVariable("SETTLEMENT", here.Name);
                Log.Info(text.ToString());
                if (Campaign.Current.CurrentMenuContext != null) Campaign.Current.GameMenuManager.RefreshMenuOptions(Campaign.Current.CurrentMenuContext);
            }
            catch (Exception e)
            {
                Log.Error("mounting a head", e);
            }
        }

        private void DailyTick()
        {
            _spikes.RemoveAll(x => KnowledgeBehavior.Today > x.LastDay);
            foreach (Spike spike in _spikes)
            {
                Settlement place = Settlement.Find(spike.SettlementId);
                if (place == null) continue;
                foreach (MobileParty party in MobileParty.AllLordParties)
                {
                    if (party.MapFaction == null || !party.MapFaction.IsAtWarWith(place.MapFaction)
                        || party.GetPosition2D.Distance(place.GetPosition2D) > Range) continue;
                    // The game fades this by a tenth each day, so a long siege levels out at -20, or -30 for the victim's own side.
                    party.RecentEventsMorale -= party.MapFaction.StringId == spike.FactionId ? 3f : 2f;
                }
            }
        }

        private void OnOwnerChanged(Settlement settlement, bool openToClaim, Hero newOwner, Hero oldOwner, Hero capturer, ChangeOwnerOfSettlementAction.ChangeOwnerOfSettlementDetail detail)
        {
            if (settlement.OwnerClan != Clan.PlayerClan) _spikes.RemoveAll(x => x.SettlementId == settlement.StringId);
        }
    }
}
