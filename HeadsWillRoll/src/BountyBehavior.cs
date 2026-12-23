using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace HeadsWillRoll
{
    public class Bounty
    {
        public string KingdomId = "", TargetId = "";
        public int Gold, LastDay;

        public string Write() { return KingdomId + "|" + TargetId + "|" + Gold + "|" + LastDay; }

        public static Bounty Read(string line)
        {
            string[] p = (line ?? "").Split('|');
            if (p.Length < 4 || !int.TryParse(p[2], out int gold) || !int.TryParse(p[3], out int day)) return null;
            return new Bounty { KingdomId = p[0], TargetId = p[1], Gold = gold, LastDay = day };
        }
    }

    /// <summary>Kingdoms at war put a price on enemy lords. Any clan leader of that kingdom can pay it out.</summary>
    public class BountyBehavior : CampaignBehaviorBase
    {
        private const int Lasts = 60;
        private readonly SeveredHeadBehavior _heads;
        private List<Bounty> _bounties = new List<Bounty>();

        public BountyBehavior(SeveredHeadBehavior heads) { _heads = heads; }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, DailyTick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = _bounties.Select(b => b.Write()).ToList();
            store.SyncData("hwr_bounties", ref lines);
            _bounties = (lines ?? new List<string>()).Select(Bounty.Read).Where(b => b != null).ToList();
        }

        private void DailyTick()
        {
            _bounties.RemoveAll(IsOver);
            foreach (Kingdom kingdom in Kingdom.All)
            {
                if (kingdom.IsEliminated || kingdom.Leader == null || kingdom.Leader == Hero.MainHero || _bounties.Any(b => b.KingdomId == kingdom.StringId)) continue;
                if (MBRandom.RandomFloat < Settings.BountyDailyChance) Offer(kingdom);
            }
        }

        private bool IsOver(Bounty b)
        {
            Kingdom kingdom = PendingWars.Find<Kingdom>(b.KingdomId);
            if (kingdom == null || kingdom.IsEliminated || KnowledgeBehavior.Today > b.LastDay) return true;
            if (_heads.IsCarrying(b.TargetId)) return false;       // earned already: honoured even if peace breaks out
            Hero target = Hero.Find(b.TargetId);
            return target == null || !target.IsAlive || target.Clan == Clan.PlayerClan || target.MapFaction == null || !kingdom.IsAtWarWith(target.MapFaction);
        }

        public void Offer(Kingdom kingdom)
        {
            List<Hero> targets = Kingdom.All.Where(k => k != kingdom && !k.IsEliminated && k.IsAtWarWith(kingdom)).SelectMany(k => k.AliveLords)
                .Where(h => h.IsLord && !h.IsChild && h.Clan != null && h.Clan != Clan.PlayerClan
                            && (h.IsClanLeader || h.PartyBelongedTo?.LeaderHero == h)).ToList();
            if (targets.Count == 0) return;
            Place(kingdom, targets[MBRandom.RandomInt(targets.Count)]);
        }

        public void Place(Kingdom kingdom, Hero target)
        {
            _bounties.RemoveAll(b => b.KingdomId == kingdom.StringId);
            var bounty = new Bounty
            {
                KingdomId = kingdom.StringId,
                TargetId = target.StringId,
                Gold = Verdict.BountyReward(HeadRecord.RankOf(target), Settings.BountyRewardMultiplier),
                LastDay = KnowledgeBehavior.Today + Lasts
            };
            _bounties.Add(bounty);
            var text = new TextObject("{=hwr_bounty_news}{RULER} of the {KINGDOM} offers {GOLD} denars for the head of {TARGET}.");
            text.SetTextVariable("KINGDOM", kingdom.Name);
            Log.Info(Fill(text, kingdom, bounty).ToString());
        }

        private static TextObject Fill(TextObject text, Kingdom kingdom, Bounty b)
        {
            Hero target = Hero.Find(b.TargetId);
            text.SetTextVariable("RULER", kingdom.Leader.Name);
            text.SetTextVariable("GOLD", b.Gold);
            text.SetTextVariable("TARGET", target.Name);
            text.SetTextVariable("CLAN", target.Clan.Name);
            return text;
        }

        /// <summary>The player has just taken a head somebody is paying for: leave time to deliver it.</summary>
        public List<string> OnHeadTaken(string victimId)
        {
            var told = new List<string>();
            foreach (Bounty b in _bounties.Where(x => x.TargetId == victimId))
            {
                b.LastDay = KnowledgeBehavior.Today + Lasts;
                Kingdom kingdom = PendingWars.Find<Kingdom>(b.KingdomId);
                if (kingdom == null) continue;
                var text = new TextObject("{=hwr_bounty_taken}The {KINGDOM} will pay {GOLD} denars for this head. Any clan leader of theirs can settle up.");
                text.SetTextVariable("KINGDOM", kingdom.Name);
                text.SetTextVariable("GOLD", b.Gold);
                told.Add(text.ToString());
            }
            return told;
        }

        public Bounty Payable(Hero payer, string victimId)
        {
            if (payer?.MapFaction == null || !(payer.IsFactionLeader || payer.IsClanLeader)) return null;
            return _bounties.FirstOrDefault(b => b.TargetId == victimId && b.KingdomId == payer.MapFaction.StringId);
        }

        public void Close(Bounty b) { _bounties.Remove(b); }

        private void AddDialogs(CampaignGameStarter s)
        {
            s.AddPlayerLine("hwr_bounty_ask", "hero_main_options", "hwr_bounty_tell", "{=!}{HWR_BOUNTY_ASK}", AnyOffer, _heads.NewWording);
            s.AddDialogLine("hwr_bounty_tell", "hwr_bounty_tell", "lord_pretalk", "{=!}{HWR_BOUNTY}[if:convo_thinking]", TellOffer, null);
        }

        private static Kingdom ListenersKingdom()
        {
            Hero hero = Hero.OneToOneConversationHero;
            return hero == null || !hero.IsLord || hero.IsPrisoner || hero.Clan == Clan.PlayerClan ? null : hero.MapFaction as Kingdom;
        }

        private Bounty Current(Kingdom kingdom)
        {
            Bounty b = kingdom?.Leader == null ? null : _bounties.FirstOrDefault(x => x.KingdomId == kingdom.StringId);
            return b == null || Hero.Find(b.TargetId)?.Clan == null ? null : b;
        }

        private bool AnyOffer()
        {
            if (Current(ListenersKingdom()) == null) return false;
            MBTextManager.SetTextVariable("HWR_BOUNTY_ASK", _heads.Phrase("bounty_ask"));
            return true;
        }

        private bool TellOffer()
        {
            Kingdom kingdom = ListenersKingdom();
            Bounty b = Current(kingdom);
            if (b == null) return false;
            MBTextManager.SetTextVariable("HWR_BOUNTY", Fill(_heads.Phrase("bounty_tell"), kingdom, b));
            return true;
        }
    }
}
