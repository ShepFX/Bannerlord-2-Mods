using System;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;

namespace ShepsRoguery
{
    /// <summary>Works with Heads Will Roll when it is installed, without needing it.</summary>
    public static class HeadsBridge
    {
        private static FieldInfo _ignore;
        private static bool _looked;

        public static bool Available
        {
            get
            {
                if (!_looked)
                {
                    _looked = true;
                    _ignore = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "HeadsWillRoll")
                        ?.GetType("HeadsWillRoll.Witnesses")?.GetField("Ignore", BindingFlags.Public | BindingFlags.Static);
                }
                return _ignore != null;
            }
        }

        /// <summary>Kills the victim as an execution that nobody saw, which leaves a head in the player's inventory.</summary>
        public static bool TakeHead(Hero victim)
        {
            if (!Available || victim == null || !victim.IsAlive) return false;
            _ignore.SetValue(null, true);
            try { KillCharacterAction.ApplyByExecution(victim, Hero.MainHero, false, true); }
            finally { _ignore.SetValue(null, false); }
            return !victim.IsAlive;
        }
    }
}
