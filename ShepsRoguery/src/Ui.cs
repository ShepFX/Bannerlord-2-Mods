using System;
using System.Collections.Generic;
using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace ShepsRoguery
{
    /// <summary>One thing the player can pick in Ui.Ask.</summary>
    public class Choice
    {
        public string Label, Hint;
        public bool Enabled;
        public Action Then;
        public Choice(string label, string hint, Action then, bool enabled = true) { Label = label; Hint = hint; Then = then; Enabled = enabled; }
    }

    /// <summary>Everything the mod shows the player outside menus and dialogue.</summary>
    public static class Ui
    {
        private static readonly List<Action> Waiting = new List<Action>();

        private static bool Talking { get { return Campaign.Current?.ConversationManager != null && Campaign.Current.ConversationManager.IsConversationInProgress; } }

        /// <summary>A short line in the corner of the screen.</summary>
        public static void Log(string text)
        {
            if (Talking) Waiting.Add(() => InformationManager.DisplayMessage(new InformationMessage(text)));
            else InformationManager.DisplayMessage(new InformationMessage(text));
        }

        public static void Error(string doing, Exception e)
        {
            Debug.Print("[ShepsRoguery] Error while " + doing + ": " + e);
            InformationManager.DisplayMessage(new InformationMessage("[Shep's Roguery] Error while " + doing + ": " + e.Message, Colors.Red));
        }

        /// <summary>A panel in the middle of the screen that explains what happened. Empty paragraphs are skipped.</summary>
        public static void Panel(string title, params string[] paragraphs) { Panel(title, null, paragraphs); }

        public static void Panel(string title, Action afterwards, params string[] paragraphs)
        {
            List<string> text = paragraphs.Where(p => !string.IsNullOrEmpty(p)).ToList();
            if (text.Count == 0 || !Settings.EventPanels)
            {
                foreach (string line in text) Log(line);
                Try("following up", afterwards);
                return;
            }
            When(() => InformationManager.ShowInquiry(new InquiryData(title, string.Join("\n\n", text), true, false, "Continue", "",
                () => Try("following up", afterwards), null), true));
        }

        /// <summary>
        /// A panel with choices. With canClose the player may close it without choosing, which runs otherwise (may be null).
        /// </summary>
        public static void Ask(string title, string text, IEnumerable<Choice> choices, bool canClose = true, Action otherwise = null)
        {
            List<InquiryElement> options = choices.Where(c => c != null).Select(c => new InquiryElement(c, c.Label, null, c.Enabled, c.Hint ?? "")).ToList();
            if (options.Count == 0) { Try("following up", otherwise); return; }
            When(() => MBInformationManager.ShowMultiSelectionInquiry(new MultiSelectionInquiryData(title, text, options, canClose, 1, 1, "Choose", canClose ? "Leave it" : "",
                picked => Try("acting on a choice", (picked.FirstOrDefault()?.Identifier as Choice)?.Then), _ => Try("following up", otherwise)), true));
        }

        /// <summary>Runs an action; a mistake in it is reported instead of crashing the game.</summary>
        public static void Try(string doing, Action action)
        {
            try { action?.Invoke(); }
            catch (Exception e) { Error(doing, e); }
        }

        private static void When(Action show)
        {
            if (Talking) Waiting.Add(show);
            else show();
        }

        public static void ConversationOver()
        {
            List<Action> due = Waiting.ToList();
            Waiting.Clear();
            foreach (Action a in due) Try("showing a message", a);
        }

        public static void Reset() { Waiting.Clear(); }

        /// <summary>One of several wordings, at random.</summary>
        public static string One(params string[] wordings) { return wordings[MBRandom.RandomInt(wordings.Length)]; }

        /// <summary>For dialogue lines and menus: puts text into a {VARIABLE}. Always true, so it can end a condition.</summary>
        public static bool Set(string variable, string text)
        {
            MBTextManager.SetTextVariable(variable, new TextObject("{=!}" + text));
            return true;
        }

        public static string Gold(int amount) { return amount.ToString("N0") + " denars"; }
    }
}
