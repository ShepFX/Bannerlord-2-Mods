using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace ShepsRoguery
{
    /// <summary>Crooked conversations: blackmail, picked pockets, gang leaders and gossip.</summary>
    public class TalkBehavior : CampaignBehaviorBase, IHasScenarios
    {
        private enum Demand { Gold, Favour, Influence }
        private enum Result { None, Good, Refused, Furious }

        // This conversation only.
        private readonly Dictionary<string, string> _said = new Dictionary<string, string>();
        private Result _result;
        private string _news = "";
        private int _amount;

        private static Ledger L { get { return Ledger.Current; } }
        private static Hero Them { get { return Hero.OneToOneConversationHero; } }
        private static Settlement Here { get { return Settlement.CurrentSettlement; } }

        public override void RegisterEvents()
        {
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, AddDialogs);
            CampaignEvents.ConversationEnded.AddNonSerializedListener(this, _ => { _said.Clear(); _result = Result.None; });
        }

        public override void SyncData(IDataStore store) { }   // secrets and waiting times live in the ledger

        // ---- Wordings ------------------------------------------------------------------------------------------

        private static readonly Dictionary<string, string[]> Lines = new Dictionary<string, string[]>
        {
            // blackmail
            ["black"] = new[] { "I have heard a story about you. I wonder if you would like it to stay a story.", "We should talk about that thing you hoped nobody knew.", "I came across some letters. Your name is in them.", "How much is my silence worth to you?" },
            ["black_ask"] = new[] { "Keep your voice down! ... What do you want?", "Who told you that? No. Never mind. Name your price.", "I see. And I had thought that we were having a pleasant talk.", "That was a long time ago. What will it take for it to stay there?" },
            ["black_gold"] = new[] { "Money. I am simple that way.", "A small gift, in coin, and I forget how to read.", "Gold. Quite a lot of it." },
            ["black_favour"] = new[] { "A favour. Call off your guards, and speak well of me.", "I want friends. Let us begin with your watchmen.", "Your good word. I have a use for one." },
            ["black_influence"] = new[] { "Your voice in council. Lend it to me.", "Influence. You have more of it than you need.", "When the lords next gather, you will find that you agree with me." },
            ["black_back"] = new[] { "Forget it. I was only curious.", "Another day. It will keep.", "Nothing. For now." },
            ["black_paid"] = new[] { "Take it. Take it, and may it burn a hole in your purse.", "There. We have never had this conversation.", "Done. If I ever hear that story again, I will know where it came from.", "Very well. You have no idea how much I dislike you just now." },
            ["black_refused"] = new[] { "Tell whom you like. Half of them know already, and the other half have done worse.", "No. I would sooner be ashamed than owned.", "You are bluffing. And even if you were not: no.", "You are too late. I told my family myself, last winter." },
            ["black_furious"] = new[] { "You dare? Get out of my sight, before I remember that dead people tell no stories!", "I will remember your face, blackmailer. I will remember it every day.", "You crawling thing. Publish it! Then we shall see which of us has more friends." },
            // pockets
            ["pick"] = new[] { "What a splendid coat. May I look at the stitching?", "You have something on your shoulder. Allow me.", "Let me shake your hand. Both hands. Yes, like that.", "Is that a bear behind you?" },
            ["pick_good"] = new[] { "You are very kind. Strange, but kind.", "Thank you. My tailor will be glad to hear it.", "What? Oh. I do not see anything. Where were we?", "People are seldom so friendly to me. How nice." },
            ["pick_nothing"] = new[] { "Is something the matter with your hand? You keep fluttering it.", "You are standing rather close.", "Were you about to ask me for a dance?" },
            ["pick_caught"] = new[] { "That is my pocket. That is your hand. I am waiting for an explanation.", "Would you like the ring as well, or only the purse? Put it back!", "Did you think that nobody had ever tried that before?", "Let go of my purse, and I may let go of your wrist." },
            // gang leaders
            ["gang"] = new[] { "Let us talk about the trade. The other trade.", "I hear you are the one to ask about certain matters.", "Is it safe to talk here?" },
            ["gang_reply"] = new[] { "It is safe. The one who listens at that door is mine. What do you need?", "For you? I have a little time. Speak softly.", "Depends who is asking. Ah, it is you. Go on." },
            ["gang_tip"] = new[] { "I need to know how this town sleeps. Who walks where, and when. (250 denars)", "What would it cost to know the watch's rounds? (250 denars)" },
            ["gang_tip_reply"] = new[] { "The sergeant drinks. His corporal sleeps. The boy on the east wall is honest, so avoid the east wall. That should do you for two weeks.", "Here. My nephew drew it. He is nine, but he has a gift. Two weeks, and then they change the rounds." },
            ["gang_tools"] = new[] { "I need tools, at a friend's price. Three sets of picks. (270 denars)", "Three sets of lockpicks. The good ones, not the ones you sell to boys. (270 denars)" },
            ["gang_tools_reply"] = new[] { "Good steel. They will not break unless you are clumsy. Do not be clumsy.", "My own smith makes them. He thinks they are for cleaning teeth." },
            ["gang_respect"] = new[] { "I came to pay my respects. (1000 denars)", "A gift, for your widows and orphans. (1000 denars)" },
            ["gang_respect_reply"] = new[] { "That is well done. People who pay without being asked are rare, and I remember them.", "The orphans thank you. Some of them are quite tall, but they are orphans." },
            ["gang_name"] = new[] { "What do people down here say about me?", "Does my name mean anything in the cellars?" },
            ["gang_back"] = new[] { "Nothing today.", "Another time. Too many ears." },
            // gossip
            ["gossip"] = new[] { "You must hear all sorts of things. Anything interesting?", "What are people whispering about?", "I collect stories. Do you have any?" },
            ["gossip_reply"] = new[] { "I might. My memory is terrible, though. It gets better when I hold something shiny.", "People talk, and I have ears. What is it worth to you?", "Oh, this and that. It depends who is asking, and how nicely." },
            ["gossip_pay"] = new[] { "Perhaps this will help your memory. (150 denars)", "Here. Something shiny. (150 denars)" },
            ["gossip_charm"] = new[] { "Surely you can tell a friend.", "I bet you know more than the lord of this place does." },
            ["gossip_quiet"] = new[] { "I would like people to forget that I was here. (400 denars)", "Could you see to it that nobody remembers me? (400 denars)" },
            ["gossip_back"] = new[] { "Never mind.", "It was only a thought." },
            ["gossip_dud"] = new[] { "The baker's wife has a new hat. ... That is all. It is a very quiet town.", "They say it will rain. They said so yesterday as well.", "I heard that somebody is asking a lot of questions. Come to think of it, that was you." },
            ["gossip_quiet_reply"] = new[] { "Were you here? I never saw you. There you are, it works already.", "By tomorrow, you will have been a tall man with a red beard." }
        };

        private string Word(string id)
        {
            if (!_said.TryGetValue(id, out string text)) _said[id] = text = Ui.One(Lines[id]);
            return text;
        }

        public static IEnumerable<string> LineIds { get { return Lines.Keys; } }

        // ---- Building the dialogue --------------------------------------------------------------------------------

        private void AddDialogs(CampaignGameStarter s)
        {
            // Blackmail: lords whose secret the player knows.
            Player(s, "black", "hero_main_options", "sr_black_ask", CanBlackmail, () => _result = Result.None);
            Npc(s, "black_ask", "sr_black_ask", "sr_black_pick", "[if:convo_shocked][ib:nervous]");
            Player(s, "black_gold", "sr_black_pick", "sr_black_end", null, () => Squeeze(Demand.Gold), () => " (about " + Ui.Gold(Ransom(Them)) + ")");
            Player(s, "black_favour", "sr_black_pick", "sr_black_end", null, () => Squeeze(Demand.Favour));
            Player(s, "black_influence", "sr_black_pick", "sr_black_end", () => Clan.PlayerClan.Kingdom != null && Them?.Clan != null && Them.Clan.Influence >= 20f, () => Squeeze(Demand.Influence));
            Player(s, "black_back", "sr_black_pick", "lord_pretalk");
            Npc(s, "black_paid", "sr_black_end", "lord_pretalk", "[if:convo_grave][ib:closed]", () => _result == Result.Good);
            Npc(s, "black_furious", "sr_black_end", "lord_pretalk", "[if:convo_furious][ib:aggressive]", () => _result == Result.Furious);
            Npc(s, "black_refused", "sr_black_end", "lord_pretalk", "[if:convo_stern][ib:closed]");

            // Picking a lord's pocket.
            Player(s, "pick", "hero_main_options", "sr_pick_end", CanPick, Pick, () => " (Pick " + Them?.Name + "'s pocket: " + PickChance(Them) + "%)");
            Npc(s, "pick_good", "sr_pick_end", "lord_pretalk", "[if:convo_calm_friendly]", () => _result == Result.Good);
            Npc(s, "pick_caught", "sr_pick_end", "lord_pretalk", "[if:convo_furious][ib:aggressive]", () => _result == Result.Furious);
            Npc(s, "pick_nothing", "sr_pick_end", "lord_pretalk", "[if:convo_confused_normal]");

            // Gang leaders.
            Player(s, "gang", "hero_main_options", "sr_gang_ask", () => Decent(Them) && Them.IsGangLeader);
            Npc(s, "gang_reply", "sr_gang_ask", "sr_gang_pick", "[if:convo_nonchalant]");
            Player(s, "gang_tip", "sr_gang_pick", "sr_gang_tip", () => Here != null && !L.Cased(Here), () => { Spend(250); L.Case(Here); }, null, 250);
            Npc(s, "gang_tip_reply", "sr_gang_tip", "lord_pretalk", "[if:convo_approving]");
            Player(s, "gang_tools", "sr_gang_pick", "sr_gang_tools", null, () => { Spend(270); L.Add(Gear.Lockpicks, 3); Ui.Log("Lockpicks: " + L.Has(Gear.Lockpicks) + "."); }, null, 270);
            Npc(s, "gang_tools_reply", "sr_gang_tools", "lord_pretalk", "[if:convo_approving]");
            Player(s, "gang_respect", "sr_gang_pick", "sr_gang_respect", () => !L.Holds("busy:respect:" + Them?.StringId), PayRespects, null, 1000);
            Npc(s, "gang_respect_reply", "sr_gang_respect", "lord_pretalk", "[if:convo_grateful]");
            Player(s, "gang_name", "sr_gang_pick", "sr_gang_name");
            Say(s, "gang_name_reply", "sr_gang_name", "lord_pretalk", "[if:convo_thinking]", Reputation);
            Player(s, "gang_back", "sr_gang_pick", "lord_pretalk");

            // Gossip, from notables and from the tavern keeper.
            Gossip(s, "n", "hero_main_options", "lord_pretalk", () => Decent(Them) && Them.IsNotable && !Them.IsGangLeader);
            Gossip(s, "t", "tavernkeeper_talk", "tavernkeeper_pretalk", () => true);
        }

        private void Gossip(CampaignGameStarter s, string who, string from, string back, Func<bool> when)
        {
            string ask = "sr_gossip_ask_" + who, pick = "sr_gossip_pick_" + who, end = "sr_gossip_end_" + who, quiet = "sr_gossip_quiet_" + who;
            Player(s, "gossip", from, ask, () => Here != null && L != null && when(), () => _news = "", null, 0, who);
            Npc(s, "gossip_reply", ask, pick, "[if:convo_thinking]", null, who);
            Player(s, "gossip_pay", pick, end, NotAskedYet, () => { Spend(150); Listen(75); }, null, 150, who);
            Player(s, "gossip_charm", pick, end, NotAskedYet, () => Listen(CharmChance), () => " (" + CharmChance + "%)", 0, who);
            Player(s, "gossip_quiet", pick, quiet, () => L.Heat(Here) >= 5f, () => { Spend(400); L.AddHeat(Here, -25f); }, null, 400, who);
            Player(s, "gossip_back", pick, back, null, null, null, 0, who);
            Say(s, "gossip_news_" + who, end, back, "[if:convo_mocking_teasing]", () => _news == "" ? Word("gossip_dud") : _news);
            Npc(s, "gossip_quiet_reply", quiet, back, "[if:convo_approving]", null, who);
        }

        /// <summary>Something the player can say. Options share the screen, so each has a text variable of its own.</summary>
        private void Player(CampaignGameStarter s, string id, string from, string to, Func<bool> when = null, Action then = null, Func<string> suffix = null, int cost = 0, string copy = "")
        {
            string name = "sr_" + id + (copy == "" ? "" : "_" + copy), slot = name.ToUpperInvariant();
            s.AddPlayerLine(name, from, to, "{=!}{" + slot + "}",
                () => (when == null || when()) && Ui.Set(slot, Word(id) + (suffix == null ? "" : suffix())), () => Ui.Try("talking", then), 100,
                cost <= 0 ? null : (ConversationSentence.OnClickableConditionDelegate)(delegate(out TextObject why)
                {
                    bool can = Hero.MainHero.Gold >= cost;
                    why = can ? null : new TextObject("{=!}You need " + cost + " denars.");
                    return can;
                }));
        }

        private void Npc(CampaignGameStarter s, string id, string from, string to, string mood, Func<bool> when = null, string copy = "")
        {
            Say(s, id + (copy == "" ? "" : "_" + copy), from, to, mood, () => Word(id), when);
        }

        /// <summary>Something the other person says. The first line that fits is used, so put the plain one last.</summary>
        private static void Say(CampaignGameStarter s, string id, string from, string to, string mood, Func<string> text, Func<bool> when = null)
        {
            s.AddDialogLine("sr_" + id, from, to, "{=!}{SR_SAY}" + mood, () => (when == null || when()) && Ui.Set("SR_SAY", text()), null);
        }

        // ---- Who can be talked to like this ------------------------------------------------------------------------

        /// <summary>A free adult outside the player's clan who is not about to attack.</summary>
        private static bool Decent(Hero h)
        {
            return h != null && L != null && h.IsAlive && !h.IsPrisoner && !h.IsChild && h.Clan != Clan.PlayerClan && !h.IsPlayerCompanion && !Hero.MainHero.IsPrisoner
                   && !HeroHelper.WillLordAttack() && MobileParty.MainParty?.MapEvent == null;
        }

        private static bool CanBlackmail() { return Decent(Them) && Them.IsLord && L.KnowsSecretOf(Them); }

        private static bool CanPick()
        {
            return Decent(Them) && Them.IsLord && Them.Clan != null && !L.Holds("busy:pocket:" + Them.StringId)
                   && Them.MapFaction != null && !Them.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction);
        }

        private static void Spend(int gold) { GiveGoldAction.ApplyBetweenCharacters(Hero.MainHero, null, Math.Min(gold, Hero.MainHero.Gold)); }

        // ---- Blackmail ------------------------------------------------------------------------------------------------

        private static int Ransom(Hero h)
        {
            if (h?.Clan == null) return 0;
            Hero payer = h.Clan.Leader ?? h;
            return Math.Max(100, Math.Min(payer.Gold / 4, Ledger.Reward(2500f + 2500f * h.Clan.Tier)));
        }

        /// <summary>Chance in percent that a lord gives in. Free of game objects, so it is easy to test.</summary>
        public static int BlackmailChance(int roguery, int charm, int rank, int honor, int valor, int calculating, int bonus)
        {
            return Math.Max(10, Math.Min(95, 60 + roguery / 8 + charm / 10 + rank * 3 - honor * 12 - valor * 8 + calculating * 8 + bonus));
        }

        private void Squeeze(Demand demand)
        {
            Hero h = Them;
            _result = Result.Refused;
            if (h == null) return;
            int honor = h.GetTraitLevel(DefaultTraits.Honor), valor = h.GetTraitLevel(DefaultTraits.Valor);
            int bonus = Settings.OddsBonus + (demand == Demand.Favour ? 10 : demand == Demand.Influence ? -5 : 0);
            int chance = BlackmailChance(Ledger.Roguery, Hero.MainHero.GetSkillValue(DefaultSkills.Charm), L.Rank, honor, valor, h.GetTraitLevel(DefaultTraits.Calculating), bonus);
            L.SpendSecretOf(h);                                   // a story only works once
            L.Count("blackmail");
            if (!Ledger.Roll(chance))
            {
                if (honor + valor > 0 || Ledger.Roll(35))
                {
                    _result = Result.Furious;
                    ChangeRelationAction.ApplyPlayerRelation(h, -25);
                    if (Here != null && Here.OwnerClan == h.Clan) L.AddHeat(Here, 20f);
                }
                else ChangeRelationAction.ApplyPlayerRelation(h, -10);
                Ledger.Learn(50f);
                Ui.Log("The blackmail failed, and the secret about " + h.Name + " is worth nothing now.");
                return;
            }
            _result = Result.Good;
            Ledger.Learn(200f);
            L.AddStanding(6);
            switch (demand)
            {
                case Demand.Gold:
                    _amount = Ransom(h);
                    GiveGoldAction.ApplyBetweenCharacters(h.Clan.Leader ?? h, Hero.MainHero, Math.Min(_amount, (h.Clan.Leader ?? h).Gold));
                    ChangeRelationAction.ApplyPlayerRelation(h, -12);
                    break;
                case Demand.Favour:
                    foreach (Settlement s in h.Clan.Settlements.ToList()) L.AddHeat(s, -50f);
                    if (h.MapFaction != null && h.MapFaction.MainHeroCrimeRating > 0f) ChangeCrimeRatingAction.Apply(h.MapFaction, -Math.Min(25f, h.MapFaction.MainHeroCrimeRating));
                    ChangeRelationAction.ApplyPlayerRelation(h, -5);
                    Hero ruler = h.MapFaction?.Leader;
                    if (ruler != null && ruler != h && ruler != Hero.MainHero) ChangeRelationAction.ApplyPlayerRelation(ruler, 5);
                    Ui.Log("The guards in every place that belongs to the " + h.Clan.Name + " clan are less alert now.");
                    break;
                default:
                    _amount = (int)Math.Min(60f, Math.Max(10f, h.Clan.Influence * 0.25f));
                    ChangeClanInfluenceAction.Apply(h.Clan, -_amount);
                    ChangeClanInfluenceAction.Apply(Clan.PlayerClan, _amount);
                    ChangeRelationAction.ApplyPlayerRelation(h, -12);
                    Ui.Log("You gained " + _amount + " influence.");
                    break;
            }
        }

        // ---- Pockets --------------------------------------------------------------------------------------------------

        private static int PickChance(Hero h)
        {
            if (h == null) return 5;
            int wary = h.GetTraitLevel(DefaultTraits.Calculating) * 8 + h.GetSkillValue(DefaultSkills.Roguery) / 6;
            return Rules.Chance(35, Ledger.Roguery, L.Heat(Here) / 2f, false, L.Rank, Settings.OddsBonus - wary);
        }

        private void Pick()
        {
            Hero h = Them;
            _result = Result.Refused;
            if (h == null) return;
            int chance = PickChance(h);
            L.Hold("busy:pocket:" + h.StringId, 30);
            if (Ledger.Roll(chance))
            {
                _result = Result.Good;
                Ledger.Learn(140f);
                L.AddStanding(4);
                int gold = Math.Min(h.Gold, Ledger.Reward(StreetTools.Between(150, 500)));
                if (gold > 0) GiveGoldAction.ApplyBetweenCharacters(h, Hero.MainHero, gold, true);
                string found = Ui.One("a purse", "a purse and half a biscuit", "a purse and a very bad poem about a horse", "a purse, a key to nothing in particular, and somebody else's ring");
                string got = "You took " + found + " from " + h.Name + ". " + (gold > 0 ? "You are " + Ui.Gold(gold) + " richer." : "There was no money in it.");
                if (Ledger.Roll(30))
                {
                    L.LearnSecretOf(h);
                    Ui.Panel("Light fingers", got, "There was a letter in it, too. You now know a secret about " + h.Name + ". You can use it the next time you talk.");
                }
                else Ui.Panel("Light fingers", got);
                return;
            }
            Ledger.Learn(40f);
            if (Ledger.Roll(45)) { Ui.Log("You got nothing, but " + h.Name + " did not notice."); return; }
            _result = Result.Furious;
            L.Count("caught");
            ChangeRelationAction.ApplyPlayerRelation(h, -15);
            if (Here != null) { L.AddHeat(Here, 12f); Trouble.Wanted(Here, 0.5f); }
            Ui.Log("You got nothing, and " + h.Name + " caught you.");
        }

        // ---- Gang leaders ------------------------------------------------------------------------------------------------

        private void PayRespects()
        {
            Spend(1000);
            L.Hold("busy:respect:" + Them.StringId, 20);
            ChangeRelationAction.ApplyPlayerRelation(Them, 6);
            L.AddStanding(12);
        }

        private string Reputation()
        {
            int next = Rules.NextRankAt(L.Standing);
            string say;
            switch (L.Rank)
            {
                case 0: say = "Nothing. Nothing at all. That is not an insult, some people pay for that."; break;
                case 1: case 2: say = "They say that you are a " + L.RankName + ". It is a start. We have all held a purse for the first time."; break;
                case 3: case 4: say = "You are the " + L.RankName + " they talk about. Shopkeepers have begun to buy better locks. The locksmiths send their thanks."; break;
                default: say = L.RankName + ". Children play at being you. The one who has to be the guard always cries."; break;
            }
            if (L.Tally("jailed") > 0) say += " They also say that you know our dungeons better than the rats do.";
            return say + (next > 0 ? " (Standing " + L.Standing + ", next rank at " + next + ")" : " (Standing " + L.Standing + ")");
        }

        // ---- Gossip ------------------------------------------------------------------------------------------------------

        private static int CharmChance { get { return Math.Max(10, Math.Min(80, 20 + Hero.MainHero.GetSkillValue(DefaultSkills.Charm) / 4 + Settings.OddsBonus)); } }
        private static bool NotAskedYet() { return Here != null && !L.Holds("busy:gossip:" + Here.StringId); }

        private void Listen(int chance)
        {
            _news = "";
            if (Here == null) return;
            L.Hold("busy:gossip:" + Here.StringId, 6);
            Ledger.Learn(20f);
            if (!Ledger.Roll(chance)) return;
            Settlement town = Here.IsVillage ? Here.Village.Bound : Here;
            if (!L.Cased(Here) && Ledger.Roll(45))
            {
                L.Case(Here, 10);
                _news = Here.IsVillage ? Ui.One("Everybody goes to bed when it gets dark. The dog as well.", "The spare key to the headman's house is under the flowerpot. Everybody knows. Nobody is supposed to.")
                    : Ui.One("The night watch plays cards behind the granary. All of it. From midnight until somebody wins.", "They changed the locks last month. The old keys still work. Nobody has dared to tell anyone.");
                Ui.Log("Jobs in " + Here.Name + " will be easier for ten days.");
                return;
            }
            Hero h = StreetTools.SomeoneWithASecret(town, Them);
            if (h == null) return;
            L.LearnSecretOf(h);
            _news = Ui.One("You did not hear this from me. But " + h.Name + " has been sending money to a house where nobody of that name lives.",
                h.Name + "? Oh, there is a story there. It has two weddings in it. In the same week.",
                "Ask " + h.Name + " what really happened to the grain. Then stand well back.");
            Ui.Log("You know a secret about " + h.Name + ". Mention it when you next talk to them.");
        }

        // ---- Test scenarios ------------------------------------------------------------------------------------------------

        public IEnumerable<Scenario> Scenarios()
        {
            yield return new Scenario("Talk: blackmail a lord", "You learn a secret about a clan leader and meet them at once.", () =>
            {
                Hero h = StreetTools.FreeLeader();
                if (h != null) L.LearnSecretOf(h);
                StreetTools.Talk(h);
            });
            yield return new Scenario("Talk: pick a lord's pocket", "Meet a clan leader whose pockets are full.", () =>
            {
                Hero h = StreetTools.FreeLeader();
                if (h != null) L.Drop("busy:pocket:" + h.StringId);
                StreetTools.Talk(h);
            });
            yield return new Scenario("Talk: a gang leader", "Meet the nearest gang leader. Asking for the watch's rounds needs you to be in a town.", () =>
                StreetTools.Talk(Notable(h => h.IsGangLeader)));
            yield return new Scenario("Talk: gossip with a notable", "Meet somebody here who talks too much. Towns and villages only.", () =>
            {
                if (Here != null) { L.Drop("busy:gossip:" + Here.StringId); L.AddHeat(Here, 20f); }
                StreetTools.Talk(Notable(h => !h.IsGangLeader));
            });
            yield return new Scenario("Talk: learn five secrets", "About people you have met, where possible.", () =>
            {
                var names = new List<string>();
                for (int i = 0; i < 5; i++)
                {
                    Hero h = StreetTools.SomeoneWithASecret(Here);
                    if (h == null) break;
                    L.LearnSecretOf(h);
                    names.Add(h.Name.ToString());
                }
                Ui.Panel("Secrets", "You now know something about: " + string.Join(", ", names) + ".");
            });
        }

        private static Hero Notable(Func<Hero, bool> fits)
        {
            Hero local = Here?.Notables.FirstOrDefault(fits);
            return local ?? StreetTools.Nearest(s => s.IsTown && s.Notables.Any(fits))?.Notables.FirstOrDefault(fits);
        }
    }
}
