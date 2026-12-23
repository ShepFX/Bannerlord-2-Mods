using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;

namespace ShepsRoguery
{
    /// <summary>Values from ModuleData/settings.xml. Anything missing keeps the default below.</summary>
    public static class Settings
    {
        public static bool TestScenarios = false;
        public static int OddsBonus = 0;                 // added to every chance, in percent
        public static float RewardMultiplier = 1f;
        public static float HeatPerJob = 1f;             // scales how much attention jobs attract
        public static float HeatLostPerDay = 2f;
        public static bool LiveMissions = true;
        public static int MissionGuards = 8;
        public static float AlarmSeconds = 15f;          // how long an alarm may last before a live job fails
        public static bool RoadEvents = true;
        public static float RoadEventDailyChance = 0.12f;
        public static bool BountyHunters = true;
        public static bool EventPanels = true;

        public static void Load()
        {
            Ui.Reset();
            try
            {
                string path = Path.Combine(ModuleHelper.GetModuleFullPath(SubModule.ModuleId), "ModuleData", "settings.xml");
                if (!File.Exists(path)) return;
                var doc = new XmlDocument();
                doc.Load(path);
                TestScenarios = Bool(doc, "TestScenarios", TestScenarios);
                OddsBonus = (int)Num(doc, "OddsBonus", OddsBonus);
                RewardMultiplier = Num(doc, "RewardMultiplier", RewardMultiplier);
                HeatPerJob = Num(doc, "HeatPerJob", HeatPerJob);
                HeatLostPerDay = Num(doc, "HeatLostPerDay", HeatLostPerDay);
                LiveMissions = Bool(doc, "LiveMissions", LiveMissions);
                MissionGuards = (int)Num(doc, "MissionGuards", MissionGuards);
                AlarmSeconds = Num(doc, "AlarmSeconds", AlarmSeconds);
                RoadEvents = Bool(doc, "RoadEvents", RoadEvents);
                RoadEventDailyChance = Num(doc, "RoadEventDailyChance", RoadEventDailyChance);
                BountyHunters = Bool(doc, "BountyHunters", BountyHunters);
                EventPanels = Bool(doc, "EventPanels", EventPanels);
            }
            catch (Exception e) { Ui.Error("reading settings.xml", e); }
        }

        private static string Raw(XmlDocument doc, string key) { return doc.DocumentElement?.SelectSingleNode(key)?.InnerText.Trim(); }
        private static bool Bool(XmlDocument doc, string key, bool fallback) { return bool.TryParse(Raw(doc, key), out bool v) ? v : fallback; }
        private static float Num(XmlDocument doc, string key, float fallback)
        {
            return float.TryParse(Raw(doc, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }
    }
}
