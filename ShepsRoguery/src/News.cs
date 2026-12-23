using System;
using System.Collections.Generic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Settlements;

namespace ShepsRoguery
{
    /// <summary>
    /// How the parts of the mod hear about each other's work, so that contracts can be filled by any means.
    /// Jobs: assassinate, strongroom, eavesdrop, plant, sabotage, pickpocket, burgle, smuggle, rumours, unrest, con, rustle.
    /// </summary>
    public static class News
    {
        public static event Action<string, Settlement, Hero> JobDone;

        /// <param name="target">Whoever the job was about: the victim, the person framed. May be null.</param>
        public static void Report(string job, Settlement place, Hero target = null)
        {
            Ledger.Current.Count("job_" + job);
            Action<string, Settlement, Hero> heard = JobDone;
            if (heard != null) Ui.Try("spreading the news", () => heard(job, place, target));
        }

        /// <summary>Called when a campaign starts, so nothing from the last one is still listening.</summary>
        public static void Reset() { JobDone = null; }
    }

    /// <summary>A ready-made situation for the test menu.</summary>
    public class Scenario
    {
        public string Title, Hint;
        public Action Run;
        public Scenario(string title, string hint, Action run) { Title = title; Hint = hint; Run = run; }
    }

    /// <summary>A behaviour that has situations to try out.</summary>
    public interface IHasScenarios { IEnumerable<Scenario> Scenarios(); }
}
