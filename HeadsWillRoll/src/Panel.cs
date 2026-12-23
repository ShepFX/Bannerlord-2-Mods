using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace HeadsWillRoll
{
    /// <summary>A panel in the middle of the screen that explains what has just happened and stays until it is closed.</summary>
    public static class Panel
    {
        private static readonly List<KeyValuePair<string, string>> Waiting = new List<KeyValuePair<string, string>>();

        /// <param name="lines">Paragraphs; empty ones are skipped.</param>
        public static void Show(string title, IEnumerable<string> lines)
        {
            List<string> text = lines.Where(l => !string.IsNullOrEmpty(l)).ToList();
            if (text.Count == 0) return;
            if (!Settings.EventPanels) { foreach (string line in text) Log.Info(line); return; }
            var panel = new KeyValuePair<string, string>(title, string.Join("\n\n", text));
            if (Campaign.Current?.ConversationManager != null && Campaign.Current.ConversationManager.IsConversationInProgress) Waiting.Add(panel);
            else Open(panel);
        }

        private static void Open(KeyValuePair<string, string> panel)
        {
            InformationManager.ShowInquiry(new InquiryData(panel.Key, panel.Value, true, false,
                new TextObject("{=hwr_panel_ok}Continue").ToString(), "", null, null), true);
        }

        public static void ConversationOver()
        {
            List<KeyValuePair<string, string>> panels = Waiting.ToList();
            Waiting.Clear();
            foreach (KeyValuePair<string, string> panel in panels) Open(panel);
        }

        public static void Reset() { Waiting.Clear(); }

        /// <summary>Fills in a line of text.</summary>
        public static string Line(string text, params (string Name, string Value)[] values)
        {
            var t = new TextObject(text);
            foreach ((string name, string value) in values) t.SetTextVariable(name, value);
            return t.ToString();
        }
    }
}
