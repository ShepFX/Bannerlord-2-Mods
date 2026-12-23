using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.ModuleManager;

namespace HeadsWillRoll
{
    /// <summary>Values from ModuleData/settings.xml. Anything missing keeps the default below.</summary>
    public static class Settings
    {
        public static bool SettlementLordsWitness = true;
        public static bool PrisonersWitness = false;
        public static bool FeudAngersWholeMap = false;
        public static bool AllowWar = true;
        public static float KinClanLeaderWarChance = 0.5f;
        public static int WitnessBaseDisapproval = 5;
        public static float RelationMultiplier = 1f;
        public static bool TestScenarios = false;
        public static float BountyDailyChance = 0.02f;
        public static float BountyRewardMultiplier = 1f;
        public static float RumourDailyChance = 0.004f;
        public static int SpikeDays = 30;
        public static float SpikeSecurity = 1.5f;
        public static float SpikeLoyalty = -1f;
        public static bool EventPanels = true;
        public static bool LastWords = true;
        public static float CurseMorale = 5f;
        public static bool PublicExecutions = true;
        public static bool CultureReactions = true;
        public static int HeadsmanAt = 3;
        public static int ButcherAt = 8;

        public static void Load()
        {
            Log.Reset();
            Panel.Reset();
            try
            {
                string path = Path.Combine(ModuleHelper.GetModuleFullPath(SubModule.ModuleId), "ModuleData", "settings.xml");
                if (!File.Exists(path)) return;
                var doc = new XmlDocument();
                doc.Load(path);
                SettlementLordsWitness = Bool(doc, "SettlementLordsWitness", SettlementLordsWitness);
                PrisonersWitness = Bool(doc, "PrisonersWitness", PrisonersWitness);
                FeudAngersWholeMap = Bool(doc, "FeudAngersWholeMap", FeudAngersWholeMap);
                AllowWar = Bool(doc, "AllowWar", AllowWar);
                KinClanLeaderWarChance = Num(doc, "KinClanLeaderWarChance", KinClanLeaderWarChance);
                WitnessBaseDisapproval = (int)Num(doc, "WitnessBaseDisapproval", WitnessBaseDisapproval);
                RelationMultiplier = Num(doc, "RelationMultiplier", RelationMultiplier);
                TestScenarios = Bool(doc, "TestScenarios", TestScenarios);
                BountyDailyChance = Num(doc, "BountyDailyChance", BountyDailyChance);
                BountyRewardMultiplier = Num(doc, "BountyRewardMultiplier", BountyRewardMultiplier);
                RumourDailyChance = Num(doc, "RumourDailyChance", RumourDailyChance);
                SpikeDays = (int)Num(doc, "SpikeDays", SpikeDays);
                SpikeSecurity = Num(doc, "SpikeSecurity", SpikeSecurity);
                SpikeLoyalty = Num(doc, "SpikeLoyalty", SpikeLoyalty);
                EventPanels = Bool(doc, "EventPanels", EventPanels);
                LastWords = Bool(doc, "LastWords", LastWords);
                CurseMorale = Num(doc, "CurseMorale", CurseMorale);
                PublicExecutions = Bool(doc, "PublicExecutions", PublicExecutions);
                CultureReactions = Bool(doc, "CultureReactions", CultureReactions);
                HeadsmanAt = (int)Num(doc, "HeadsmanAt", HeadsmanAt);
                ButcherAt = (int)Num(doc, "ButcherAt", ButcherAt);
            }
            catch (Exception e)
            {
                Log.Error("reading settings.xml", e);
            }
        }

        private static string Raw(XmlDocument doc, string key)
        {
            return doc.DocumentElement?.SelectSingleNode(key)?.InnerText.Trim();
        }

        private static bool Bool(XmlDocument doc, string key, bool fallback)
        {
            return bool.TryParse(Raw(doc, key), out bool v) ? v : fallback;
        }

        private static float Num(XmlDocument doc, string key, float fallback)
        {
            return float.TryParse(Raw(doc, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
        }
    }

    internal static class Log
    {
        private static readonly List<string> Waiting = new List<string>();
        private static bool _tidied;

        /// <summary>Messages share the corner of the screen with the dialogue box, so during a conversation they wait their turn.</summary>
        public static void Info(string text)
        {
            if (Campaign.Current?.ConversationManager != null && Campaign.Current.ConversationManager.IsConversationInProgress) Waiting.Add(text);
            else InformationManager.DisplayMessage(new InformationMessage(text));
        }

        /// <summary>Older messages would lie across the dialogue box. The game's own screens put them away like this too; they stay in the log.</summary>
        public static void ConversationStarted()
        {
            if (_tidied) return;
            _tidied = true;
            InformationManager.HideAllMessages();
        }

        public static void ConversationOver()
        {
            _tidied = false;
            List<string> texts = Waiting.ToList();
            Waiting.Clear();
            foreach (string text in texts) InformationManager.DisplayMessage(new InformationMessage(text));
        }

        /// <summary>A new or loaded campaign starts with nothing left over from the last one.</summary>
        public static void Reset()
        {
            _tidied = false;
            Waiting.Clear();
        }

        public static void Error(string doing, Exception e)
        {
            Debug.Print("[HeadsWillRoll] Error while " + doing + ": " + e);
            InformationManager.DisplayMessage(new InformationMessage("[Heads Will Roll] Error while " + doing + ": " + e.Message, Colors.Red));
        }
    }
}
