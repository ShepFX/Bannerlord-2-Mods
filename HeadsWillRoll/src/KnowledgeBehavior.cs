using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace HeadsWillRoll
{
    /// <summary>Everything known about one execution: when it happened and which clans know the player did it.</summary>
    public class ExecutionCase
    {
        public string VictimId = "", Name = "", ClanId = "";
        public int Day;
        public bool CaptivesSaw, Public, Settled;
        public HashSet<string> Knows = new HashSet<string>();

        public string Write()
        {
            return string.Join("|", new[] { VictimId, Name.Replace("|", " "), ClanId, Day.ToString(), CaptivesSaw ? "1" : "0",
                Public ? "1" : "0", Settled ? "1" : "0", string.Join(",", Knows) });
        }

        public static ExecutionCase Read(string line)
        {
            string[] p = (line ?? "").Split('|');
            if (p.Length < 8) return null;
            int.TryParse(p[3], out int day);
            return new ExecutionCase { VictimId = p[0], Name = p[1], ClanId = p[2], Day = day, CaptivesSaw = p[4] == "1", Public = p[5] == "1",
                Settled = p[6] == "1", Knows = new HashSet<string>(p[7].Split(',').Where(x => x != "")) };
        }
    }

    /// <summary>Keeps secrets, and sometimes fails to: soldiers and captives talk.</summary>
    public class KnowledgeBehavior : CampaignBehaviorBase
    {
        private const int QuietDays = 14, ForgottenAfterDays = 84;
        private readonly Phrases _phrases = new Phrases();
        private List<ExecutionCase> _cases = new List<ExecutionCase>();

        public static int Today { get { return (int)CampaignTime.Now.ToDays; } }

        public override void RegisterEvents()
        {
            CampaignEvents.DailyTickEvent.AddNonSerializedListener(this, SpreadRumours);
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = _cases.Select(c => c.Write()).ToList();
            store.SyncData("hwr_cases", ref lines);
            _cases = (lines ?? new List<string>()).Select(ExecutionCase.Read).Where(c => c != null).ToList();
        }

        /// <summary>Executions that at least one family is sure the player carried out.</summary>
        public int KnownKills { get { return _cases.Count(c => c.Public || c.Knows.Count > 0); } }

        /// <summary>Test scenarios only: adds executions everybody has heard about.</summary>
        public void Pretend(int count)
        {
            for (int i = 0; i < count; i++) _cases.Add(new ExecutionCase { VictimId = "hwr_test_" + _cases.Count, Name = "nobody", Day = Today, Public = true, Settled = true });
        }

        public ExecutionCase Case(string victimId) { return _cases.FirstOrDefault(c => c.VictimId == victimId); }

        public void Open(Hero victim, IEnumerable<Clan> witnesses)
        {
            _cases.RemoveAll(c => c.VictimId == victim.StringId);
            _cases.Add(new ExecutionCase
            {
                VictimId = victim.StringId,
                Name = victim.Name.ToString(),
                ClanId = victim.Clan?.StringId ?? "",
                Day = Today,
                CaptivesSaw = MobileParty.MainParty.PrisonRoster.GetTroopRoster().Any(e => e.Character != null && e.Character.IsHero && e.Character.HeroObject != victim),
                Knows = new HashSet<string>(witnesses.Where(c => c != null).Select(c => c.StringId))
            });
        }

        public bool Knows(Clan clan, string victimId)
        {
            ExecutionCase c = Case(victimId);
            return c != null && (c.Public || (clan != null && c.Knows.Contains(clan.StringId)));
        }

        public void Tell(Clan clan, string victimId)
        {
            if (clan != null) Case(victimId)?.Knows.Add(clan.StringId);
        }

        /// <summary>The family blames somebody else, so gossip about the player no longer reaches them.</summary>
        public void Settle(string victimId)
        {
            ExecutionCase c = Case(victimId);
            if (c != null) c.Settled = true;
        }

        public void MakePublic(string victimId)
        {
            ExecutionCase c = Case(victimId);
            if (c != null) c.Public = true;
        }

        private void SpreadRumours()
        {
            if (Settings.RumourDailyChance <= 0f) return;
            foreach (ExecutionCase c in _cases.ToList())
            {
                int age = Today - c.Day;
                if (c.Settled || c.Public || c.Knows.Contains(c.ClanId) || age < QuietDays || age > ForgottenAfterDays) continue;
                if (MBRandom.RandomFloat >= Settings.RumourDailyChance * (c.CaptivesSaw ? 2f : 1f)) continue;
                try { Leak(c); }
                catch (Exception e) { Log.Error("spreading a rumour", e); }
            }
        }

        public void LeakNow(string victimId)
        {
            ExecutionCase c = Case(victimId);
            if (c != null) Leak(c);
        }

        private void Leak(ExecutionCase c)
        {
            Clan clan = Campaign.Current.CampaignObjectManager.Find<Clan>(c.ClanId);
            c.Knows.Add(c.ClanId);
            if (clan == null || clan.IsEliminated || clan.Leader == null || clan == Clan.PlayerClan || clan.HasBloodFeudWithPlayer) return;

            _phrases.NewRound();
            var text = new TextObject("{=!}" + _phrases.Pick(c.CaptivesSaw ? "leak_captive" : "leak", When.Always));
            text.SetTextVariable("VICTIM", c.Name);
            text.SetTextVariable("CLAN", clan.Name);
            // Half the time the family is certain; otherwise it stays an ugly suspicion.
            bool certain = MBRandom.RandomFloat < 0.5f;
            if (certain) WitnessedExecutionBehavior.StartFeud(clan, Hero.Find(c.VictimId));
            else ChangeRelationAction.ApplyPlayerRelation(clan.Leader, -40);
            Panel.Show(Panel.Line("{=hwr_leak_panel}Your secret is out"), new[]
            {
                text.ToString(),
                certain ? Panel.Line("{=hwr_leak_feud}They are certain it was you. The {CLAN} have a blood feud with you.", ("CLAN", clan.Name.ToString()))
                    : Panel.Line("{=hwr_leak_doubt}They cannot prove it, so there is no blood feud. But your relation with the {CLAN} has dropped by 40.", ("CLAN", clan.Name.ToString()))
            });
        }
    }
}
