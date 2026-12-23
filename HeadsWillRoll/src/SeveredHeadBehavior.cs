using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Actions;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Conversation;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ObjectSystem;
using KillDetail = TaleWorlds.CampaignSystem.Actions.KillCharacterAction.KillCharacterActionDetail;

namespace HeadsWillRoll
{
    /// <summary>Whose head an item is. Kept as plain text in the save, so it survives without a save definer.</summary>
    public class HeadRecord
    {
        public string ItemId = "", HeroId = "", Name = "", ClanId = "", FactionId = "";
        public int Rank;

        public string Write()
        {
            return string.Join("|", new[] { ItemId, HeroId, Name.Replace("|", " "), ClanId, FactionId, Rank.ToString() });
        }

        public static int RankOf(Hero h) { return h.IsKingdomLeader ? 2 : h.IsClanLeader ? 1 : 0; }

        public static HeadRecord Read(string line)
        {
            string[] p = (line ?? "").Split('|');
            if (p.Length < 6) return null;
            int.TryParse(p[5], out int rank);
            return new HeadRecord { ItemId = p[0], HeroId = p[1], Name = p[2], ClanId = p[3], FactionId = p[4], Rank = rank };
        }
    }

    /// <summary>Gives the player the head, lets them present it in conversation, and deals with the fallout.</summary>
    public class SeveredHeadBehavior : CampaignBehaviorBase
    {
        public const int Slots = 100;
        public static string SlotId(int n) { return "hwr_severed_head_" + n.ToString("000"); }

        private List<HeadRecord> _heads = new List<HeadRecord>();
        private List<string> _judged = new List<string>();
        private readonly KnowledgeBehavior _knowledge;
        private readonly PendingWars _wars;
        private readonly LastWordsBehavior _lastWords;
        private readonly ReputationBehavior _reputation;
        public readonly BountyBehavior Bounties;

        // Current conversation only.
        private HeadRecord _shown;
        private Reaction _reaction;
        private int _change;
        private bool _war, _sameClan, _believed;
        private Hero _culprit;
        private Bounty _bounty;
        private Burial _burial;

        private readonly Phrases _phrases = new Phrases();
        private List<string> _shownTo = new List<string>();   // people who have been given a head before
        private string _victimName = "", _culpritName = "", _lastSpokenTo = "";
        private int _victimRank;

        private enum Burial { Peace, Softened, Grateful, Suspicious }

        // Rank and faction have to be read before the game hands the clan or kingdom to someone else.
        private HeadRecord _dying;

        public SeveredHeadBehavior(KnowledgeBehavior knowledge, PendingWars wars, LastWordsBehavior lastWords, ReputationBehavior reputation)
        {
            _lastWords = lastWords;
            _reputation = reputation;
            _knowledge = knowledge;
            _wars = wars;
            Bounties = new BountyBehavior(this);
        }

        public IEnumerable<HeadRecord> Carried { get { return _heads.Where(Carries); } }
        public bool IsCarrying(string victimId) { return _heads.Any(h => h.HeroId == victimId && Carries(h)); }

        public override void RegisterEvents()
        {
            CampaignEvents.BeforeHeroKilledEvent.AddNonSerializedListener(this, OnBeforeKilled);
            CampaignEvents.QuarterHourlyTickEvent.AddNonSerializedListener(this, _wars.Tick);
            CampaignEvents.OnSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        public override void SyncData(IDataStore store)
        {
            List<string> lines = _heads.Select(h => h.Write()).ToList();
            store.SyncData("hwr_heads", ref lines);
            store.SyncData("hwr_shown_to", ref _shownTo);
            _shownTo = _shownTo ?? new List<string>();
            store.SyncData("hwr_judged", ref _judged);
            store.SyncData("hwr_wars", ref _wars.Entries);
            _heads = (lines ?? new List<string>()).Select(HeadRecord.Read).Where(h => h != null).ToList();
            _judged = _judged ?? new List<string>();
            _wars.Entries = _wars.Entries ?? new List<string>();
        }

        public void MarkJudged(Hero victim) { if (!_judged.Contains(victim.StringId)) _judged.Add(victim.StringId); }
        public bool TakeJudged(Hero victim) { return _judged.Remove(victim.StringId); }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            foreach (HeadRecord head in _heads) Label(head);
            AddDialogs(starter);
        }

        // ---- Taking the head -------------------------------------------------------------------------------

        private void OnBeforeKilled(Hero victim, Hero killer, KillDetail detail, bool showNotification)
        {
            _dying = null;
            if (detail != KillDetail.Executed || killer == null || killer != Hero.MainHero) return;
            _dying = new HeadRecord
            {
                HeroId = victim.StringId,
                Name = victim.Name.ToString(),
                ClanId = victim.Clan?.StringId ?? "",
                FactionId = victim.MapFaction?.StringId ?? "",
                Rank = HeadRecord.RankOf(victim)
            };
        }

        /// <summary>Puts the head in the player's inventory. Returns what to tell the player.</summary>
        public List<string> TakeHead(Hero victim)
        {
            var told = new List<string>();
            HeadRecord head = _dying;
            _dying = null;
            if (head == null || head.HeroId != victim.StringId || MobileParty.MainParty == null) return told;
            try
            {
                string slot = FreeSlot();
                ItemObject item = slot == null ? null : Item(slot);
                if (item == null)
                {
                    told.Add("You cannot carry any more heads.");
                    return told;
                }
                head.ItemId = slot;
                _heads.Add(head);
                Label(head);
                MobileParty.MainParty.ItemRoster.AddToCounts(item, 1);
                _phrases.NewRound();
                var text = new TextObject("{=!}" + _phrases.Pick("taken", When.Always));
                text.SetTextVariable("VICTIM", head.Name);
                told.Add(text + " " + Panel.Line("{=hwr_head_use}You can show it to a lord, return it to the family for burial or mount it on your own walls."));
                told.AddRange(Bounties.OnHeadTaken(head.HeroId));
            }
            catch (Exception e)
            {
                Log.Error("taking a head", e);
            }
            return told;
        }

        private string FreeSlot()
        {
            var used = new HashSet<string>(_heads.Select(h => h.ItemId));
            string free = Enumerable.Range(1, Slots).Select(SlotId).FirstOrDefault(id => !used.Contains(id));
            if (free != null) return free;
            // Every slot has been used: recycle the oldest head the player no longer carries.
            HeadRecord gone = _heads.FirstOrDefault(h => !Carries(h));
            if (gone == null) return null;
            _heads.Remove(gone);
            return gone.ItemId;
        }

        private static ItemObject Item(string id) { return MBObjectManager.Instance.GetObject<ItemObject>(id); }

        private static bool Carries(HeadRecord head)
        {
            ItemObject item = Item(head.ItemId);
            return item != null && MobileParty.MainParty.ItemRoster.GetItemNumber(item) > 0;
        }

        /// <summary>Unused slots are typeless so shops and trade rumours ignore them; a taken head becomes goods.</summary>
        private static void Label(HeadRecord head)
        {
            ItemObject item = Item(head.ItemId);
            if (item == null) return;
            var name = new TextObject("{=hwr_item}Severed Head of {VICTIM}");
            name.SetTextVariable("VICTIM", head.Name);
            NameProperty.SetValue(item, name);
            item.Type = ItemObject.ItemTypeEnum.Goods;
        }

        public static PropertyInfo NameProperty { get { return typeof(ItemObject).GetProperty("Name"); } }

        /// <summary>The head leaves the player's hands for good.</summary>
        public void Discard(HeadRecord head)
        {
            ItemObject item = Item(head.ItemId);
            if (item != null)
            {
                MobileParty.MainParty.ItemRoster.AddToCounts(item, -1);
                item.Type = ItemObject.ItemTypeEnum.Invalid;
            }
            _heads.Remove(head);
        }

        // ---- Conversation: main menu > pick a head > say how you came by it > reaction ------------------------

        private void AddDialogs(CampaignGameStarter s)
        {
            Player(s, "present", "hero_main_options", "hwr_ask", CanPresent, OfferHeads);
            Npc(s, "ask", "hwr_ask", "hwr_pick", "[if:convo_confused_normal]");
            s.AddRepeatablePlayerLine("hwr_pick", "hwr_pick", "hwr_who", "{=!}{HWR_HEAD}", "{=hwr_other}It is a different head.", "hwr_ask", HeadOption, HeadChosen);
            Player(s, "cancel", "hwr_pick", "lord_pretalk");

            Npc(s, "who_known", "hwr_who", "hwr_claim", "[if:convo_stern][ib:closed]", ListenerKnows);
            Npc(s, "who", "hwr_who", "hwr_claim", "[if:convo_astonished]");

            Player(s, "bounty_claim", "hwr_claim", "hwr_paid", BountyOption, ClaimBounty, " ({HWR_GOLD}{GOLD_ICON})");
            Player(s, "mine", "hwr_claim", "hwr_react");
            Player(s, "frame", "hwr_claim", "hwr_blame_ask", CanFrame, OfferCulprits);
            Player(s, "bury", "hwr_claim", "hwr_buried", CanBury, Bury);
            Player(s, "claim_cancel", "hwr_claim", "lord_pretalk");

            // Owning up.
            React(s, "kin", "close_window", "[if:convo_furious][ib:aggressive]", () => _reaction == Reaction.Kin && !_war);
            React(s, "kin_war", "close_window", "[if:convo_furious][ib:aggressive]", () => _reaction == Reaction.Kin && _war);
            React(s, "grief_war", "close_window", "[if:convo_furious][ib:aggressive]", () => _reaction == Reaction.Grief && _war);
            React(s, "grief", "lord_pretalk", "[if:convo_grave][ib:closed]", () => _reaction == Reaction.Grief && !_war);
            React(s, "betrayed_war", "close_window", "[if:convo_furious][ib:warrior]", () => _reaction == Reaction.Betrayed && _war);
            React(s, "betrayed", "lord_pretalk", "[if:convo_stern][ib:closed]", () => _reaction == Reaction.Betrayed && !_war);
            React(s, "joy", "lord_pretalk", "[if:convo_delighted][ib:confident]", () => _reaction == Reaction.Joy);
            React(s, "impressed", "lord_pretalk", "[if:convo_approving]", () => _reaction == Reaction.Impressed);
            React(s, "disgust", "lord_pretalk", "[if:convo_dismayed][ib:closed]", () => _reaction == Reaction.Disgust);
            React(s, "indifferent", "lord_pretalk", "[if:convo_bored]", () => _reaction == Reaction.Indifferent);

            // Bounty.
            Npc(s, "paid", "hwr_paid", "lord_pretalk", "[if:convo_approving]");

            // Blaming somebody else.
            Npc(s, "blame_ask", "hwr_blame_ask", "hwr_blame_pick", "[if:convo_thinking]");
            s.AddRepeatablePlayerLine("hwr_blame_pick", "hwr_blame_pick", "hwr_blamed", "{=!}{HWR_CULPRIT}", "{=hwr_blame_other}It was someone else.", "hwr_blame_ask", CulpritOption, CulpritChosen);
            Player(s, "blame_cancel", "hwr_blame_pick", "hwr_who");
            Blamed(s, "caught_out", "close_window", "[if:convo_furious][ib:aggressive]", () => !_believed && (_war || _reaction == Reaction.Kin));
            Blamed(s, "caught", "lord_pretalk", "[if:convo_stern][ib:closed]", () => !_believed);
            Blamed(s, "blame_angry", "lord_pretalk", "[if:convo_grave][ib:aggressive]", () => Angry);
            Blamed(s, "blame_pleased", "lord_pretalk", "[if:convo_delighted]", () => _change > 0);
            Blamed(s, "blame_cold", "lord_pretalk", "[if:convo_undecided_closed]", () => true);

            // Burial.
            Buried(s, "bury_peace", "lord_pretalk", "[if:convo_grave]", Burial.Peace);
            Buried(s, "bury_soft", "lord_pretalk", "[if:convo_grave][ib:closed]", Burial.Softened);
            Buried(s, "bury_thanks", "lord_pretalk", "[if:convo_grateful]", Burial.Grateful);
            Buried(s, "bury_suspect", "close_window", "[if:convo_furious][ib:aggressive]", Burial.Suspicious);
        }

        /// <summary>Something the player can say. Options share the screen, so each has a text variable of its own.</summary>
        private void Player(CampaignGameStarter s, string id, string from, string to, Func<bool> when = null, Action then = null, string suffix = "")
        {
            string slot = "HWR_" + id.ToUpperInvariant();
            s.AddPlayerLine("hwr_" + id, from, to, "{=!}{" + slot + "}" + suffix,
                () => (when == null || when()) && Word(slot, id), () => then?.Invoke());
        }

        /// <summary>Something the other person says. The wording is set by whichever line turns out to fit.</summary>
        private void Npc(CampaignGameStarter s, string id, string from, string to, string mood, Func<bool> when = null, Action then = null)
        {
            s.AddDialogLine("hwr_" + id, from, to, "{=!}{HWR_SAY}" + mood, () => (when == null || when()) && Word("HWR_SAY", id), () => then?.Invoke());
        }

        private void React(CampaignGameStarter s, string id, string next, string mood, Func<bool> when)
        {
            Npc(s, id, "hwr_react", next, mood, () => _shown != null && when(), OwnUp);
        }

        private void Blamed(CampaignGameStarter s, string id, string next, string mood, Func<bool> when)
        {
            Npc(s, id, "hwr_blamed", next, mood, () => _shown != null && when(), ApplyBlame);
        }

        private void Buried(CampaignGameStarter s, string id, string next, string mood, Burial outcome)
        {
            Npc(s, id, "hwr_buried", next, mood, () => _burial == outcome);
        }

        public void NewWording() { _phrases.NewRound(); }

        private bool Word(string slot, string id)
        {
            MBTextManager.SetTextVariable(slot, Phrase(id));
            return true;
        }

        /// <summary>A wording of the line that suits the person the player is talking to.</summary>
        public TextObject Phrase(string id)
        {
            Hero hero = Hero.OneToOneConversationHero;
            When mood = _victimRank == 2 ? When.Royal : When.Always;
            if (hero != null)
            {
                if (_shownTo.Contains(hero.StringId)) mood |= When.Again;
                int nature = hero.GetTraitLevel(DefaultTraits.Mercy) + hero.GetTraitLevel(DefaultTraits.Honor);
                if (nature < 0) mood |= When.Cruel;
                if (nature > 0) mood |= When.Kind;
                mood |= Cultures.Mood(hero);
                if (_reputation.Level > 0) mood |= When.Known;
            }
            var text = new TextObject("{=!}" + _phrases.Pick(id, mood));
            text.SetTextVariable("VICTIM", _victimName);
            text.SetTextVariable("CULPRIT", _culpritName);
            text.SetTextVariable("PLAYER", Hero.MainHero.Name);
            text.SetTextVariable("TITLE", ReputationBehavior.TitleOf(_reputation.Level));
            return text;
        }

        private bool Angry { get { return _reaction == Reaction.Kin || _reaction == Reaction.Grief || _reaction == Reaction.Betrayed; } }

        // -- picking a head

        private bool CanPresent()
        {
            Log.ConversationStarted();
            Hero hero = Hero.OneToOneConversationHero;
            if (hero != null && hero.StringId != _lastSpokenTo)
            {
                _lastSpokenTo = hero.StringId;
                _phrases.NewRound();
            }
            return hero != null && !hero.IsPrisoner && !hero.IsChild && hero.Clan != Clan.PlayerClan && !hero.IsPlayerCompanion
                   && !Hero.MainHero.IsPrisoner && _heads.Any(Carries);
        }

        private void OfferHeads()
        {
            _shown = null;
            _victimRank = 0;
            _phrases.NewRound();
            ConversationSentence.SetObjectsToRepeatOver(Carried.ToList<object>());
        }

        private bool HeadOption()
        {
            if (!(ConversationSentence.CurrentProcessedRepeatObject is HeadRecord head)) return false;
            var text = new TextObject("{=hwr_option}The head of {VICTIM}.");
            text.SetTextVariable("VICTIM", head.Name);
            ConversationSentence.SelectedRepeatLine.SetTextVariable("HWR_HEAD", text);
            return true;
        }

        private void HeadChosen()
        {
            Choose(Hero.OneToOneConversationHero, ConversationSentence.SelectedRepeatObject as HeadRecord);
        }

        private void Choose(Hero hero, HeadRecord head)
        {
            _shown = head;
            if (head == null || hero == null) return;
            _victimName = head.Name;
            _victimRank = head.Rank;
            Judge(hero, head);
        }

        private void Judge(Hero hero, HeadRecord head)
        {
            Clan victimClan = PendingWars.Find<Clan>(head.ClanId);
            IFaction faction = hero.MapFaction;
            IFaction victimFaction = PendingWars.FindFaction(head.FactionId);
            _sameClan = victimClan != null && hero.Clan == victimClan;
            bool ruler = hero.IsFactionLeader;

            _reaction = Verdict.Judge(_sameClan, IsCloseRelative(hero, head.HeroId), Relation(hero, victimClan),
                faction != null && faction.StringId == head.FactionId,
                faction != null && victimFaction != null && faction != victimFaction && faction.IsAtWarWith(victimFaction),
                ruler, hero.GetTraitLevel(DefaultTraits.Mercy), hero.GetTraitLevel(DefaultTraits.Honor), head.Rank, out _change, Cultures.Leniency(hero));
            _change = (int)Math.Round(_change * Settings.RelationMultiplier);
            _war = Angry && PendingWars.Possible(faction, Hero.MainHero.MapFaction)
                   && (ruler || (_reaction == Reaction.Kin && hero.IsClanLeader && MBRandom.RandomFloat < Settings.KinClanLeaderWarChance));
        }

        private static int Relation(Hero hero, Clan other)
        {
            if (hero == null || other?.Leader == null) return 0;
            return hero.Clan != null ? hero.Clan.GetRelationWithClan(other) : hero.GetRelation(other.Leader);
        }

        private static bool IsCloseRelative(Hero hero, string victimId)
        {
            return hero.Father?.StringId == victimId || hero.Mother?.StringId == victimId
                   || hero.Children.Any(c => c.StringId == victimId) || hero.Siblings.Any(b => b.StringId == victimId);
        }

        private bool ListenerKnows()
        {
            return _shown != null && _knowledge.Knows(Hero.OneToOneConversationHero?.Clan, _shown.HeroId);
        }

        // -- owning up

        private void OwnUp()
        {
            Finish("presenting a head", (hero, head) => TakeItBadlyOrWell(hero, head, _change));
        }

        /// <summary>The listener now knows for certain that the player did it.</summary>
        private void TakeItBadlyOrWell(Hero hero, HeadRecord head, int change)
        {
            _knowledge.Tell(hero.Clan, head.HeroId);
            if (_reaction == Reaction.Kin && !hero.Clan.HasBloodFeudWithPlayer) WitnessedExecutionBehavior.StartFeud(hero.Clan, Hero.Find(head.HeroId));
            else if (change != 0) ChangeRelationAction.ApplyPlayerRelation(hero, change);
            if (_war) _wars.AgainstPlayer(hero.MapFaction);
            if (_war || _reaction == Reaction.Kin) LeaveMapEncounter(hero);
        }

        private void Finish(string doing, Action<Hero, HeadRecord> consequence)
        {
            HeadRecord head = _shown;
            Hero hero = Hero.OneToOneConversationHero;
            _shown = null;
            if (head == null || hero == null) return;
            try
            {
                Discard(head);
                consequence(hero, head);
                if (!_shownTo.Contains(hero.StringId)) _shownTo.Add(hero.StringId);
            }
            catch (Exception e)
            {
                Log.Error(doing, e);
            }
        }

        // -- bounty

        private bool BountyOption()
        {
            _bounty = _shown == null ? null : Bounties.Payable(Hero.OneToOneConversationHero, _shown.HeroId);
            if (_bounty == null) return false;
            MBTextManager.SetTextVariable("HWR_GOLD", _bounty.Gold);
            return true;
        }

        private void ClaimBounty()
        {
            Finish("paying a bounty", (hero, head) =>
            {
                Bounties.Close(_bounty);
                GiveGoldAction.ApplyBetweenCharacters(null, Hero.MainHero, _bounty.Gold);
                _knowledge.Tell(hero.Clan, head.HeroId);
                if (_change > 0) ChangeRelationAction.ApplyPlayerRelation(hero, _change);   // they pay for it, so no hard feelings
            });
        }

        // -- framing

        private bool CanFrame()
        {
            return _shown != null && !ListenerKnows() && Culprits(Hero.OneToOneConversationHero, _shown).Any();
        }

        /// <summary>Clan leaders the player has met, best suspects first.</summary>
        private List<Hero> Culprits(Hero listener, HeadRecord head)
        {
            return Clan.All.Where(c => !c.IsEliminated && !c.IsBanditFaction && c != Clan.PlayerClan && c != listener.Clan && c.StringId != head.ClanId)
                .Select(c => c.Leader).Where(h => h != null && h.IsAlive && h.IsLord && h.HasMet && h != listener)
                .OrderByDescending(h => ChanceToFrame(listener, h, head)).Take(15).ToList();
        }

        private int ChanceToFrame(Hero listener, Hero culprit, HeadRecord head)
        {
            Clan victimClan = PendingWars.Find<Clan>(head.ClanId);
            IFaction victimFaction = PendingWars.FindFaction(head.FactionId);
            return Verdict.FrameChance(Hero.MainHero.GetSkillValue(DefaultSkills.Roguery), Hero.MainHero.GetSkillValue(DefaultSkills.Charm),
                listener.GetRelation(Hero.MainHero), listener.GetRelation(culprit), Relation(culprit, victimClan),
                victimFaction != null && culprit.MapFaction != null && culprit.MapFaction.IsAtWarWith(victimFaction),
                listener.Clan != null && listener.Clan.HasBloodFeudWithPlayer, _lastWords.Blackmailed(culprit));
        }

        private void OfferCulprits()
        {
            ConversationSentence.SetObjectsToRepeatOver(Culprits(Hero.OneToOneConversationHero, _shown).ToList<object>());
        }

        private bool CulpritOption()
        {
            if (_shown == null || !(ConversationSentence.CurrentProcessedRepeatObject is Hero culprit)) return false;
            var text = new TextObject("{=hwr_culprit}It was {CULPRIT} of the {CLAN}. ({CHANCE}% chance to be believed)");
            text.SetTextVariable("CULPRIT", culprit.Name);
            text.SetTextVariable("CLAN", culprit.Clan.Name);
            text.SetTextVariable("CHANCE", ChanceToFrame(Hero.OneToOneConversationHero, culprit, _shown));
            ConversationSentence.SelectedRepeatLine.SetTextVariable("HWR_CULPRIT", text);
            return true;
        }

        private void CulpritChosen()
        {
            Accuse(ConversationSentence.SelectedRepeatObject as Hero, MBRandom.RandomFloat * 100f);
        }

        private void Accuse(Hero culprit, float roll)
        {
            _culprit = culprit;
            if (culprit == null || _shown == null) return;
            _believed = roll < ChanceToFrame(Hero.OneToOneConversationHero, culprit, _shown);
            _culpritName = culprit.Name.ToString();
        }

        private void ApplyBlame()
        {
            Hero culprit = _culprit;
            _culprit = null;
            if (culprit == null) return;
            Finish("blaming someone", (hero, head) =>
            {
                if (!_believed)
                {
                    TraitLevelingHelper.OnIncidentResolved(DefaultTraits.Honor, -100);
                    ChangeRelationAction.ApplyPlayerRelation(culprit, -15);
                    // Whatever pleasure the head might have given, being lied to spoils it.
                    TakeItBadlyOrWell(hero, head, _change > 0 ? -10 : _change - 15);
                    return;
                }
                // The culprit gets the thanks or the blame that would have been the player's.
                if (_change != 0) ChangeRelationAction.ApplyRelationChangeBetweenHeroes(culprit, hero, Math.Max(-60, _change), false);
                if (_sameClan) _knowledge.Settle(head.HeroId);
                if (Angry && hero.IsFactionLeader && PendingWars.Possible(hero.MapFaction, culprit.MapFaction)) _wars.Between(hero.MapFaction, culprit.MapFaction);
            });
        }

        // -- burial

        private bool CanBury()
        {
            Hero hero = Hero.OneToOneConversationHero;
            return _shown != null && hero != null && (_sameClan || IsCloseRelative(hero, _shown.HeroId));
        }

        private void Bury() { ResolveBurial(MBRandom.RandomFloat * 100f); }

        private void ResolveBurial(float roll)
        {
            _burial = Burial.Grateful;
            bool known = ListenerKnows();
            Finish("returning a head", (hero, head) =>
            {
                int charm = Hero.MainHero.GetSkillValue(DefaultSkills.Charm);
                if (_sameClan && hero.Clan.HasBloodFeudWithPlayer)
                {
                    if (hero.IsClanLeader && roll < Verdict.PeaceChance(charm, hero.GetTraitLevel(DefaultTraits.Mercy), hero.GetTraitLevel(DefaultTraits.Honor)))
                    {
                        _burial = Burial.Peace;
                        ChangeBloodFeudStateAction.SettleBloodFeudByRelationIncrease(hero.Clan);
                        hero.Clan.BloodFeudExecutionsDoneCount = 0;
                        hero.Clan.BloodFeudExecutionsReceivedCount = 0;
                        ChangeRelationAction.SetRelationBetweenHeroes(Hero.MainHero, hero.Clan.Leader, -30);
                        return;
                    }
                    _burial = Burial.Softened;
                    ChangeRelationAction.ApplyPlayerRelation(hero, 15);
                    return;
                }
                if (!known && roll < Verdict.SuspicionChance(charm))
                {
                    _burial = Burial.Suspicious;
                    _war = false;   // a guess is enough for a feud, not for a war
                    TakeItBadlyOrWell(hero, head, _change);
                    LeaveMapEncounter(hero);
                    return;
                }
                ChangeRelationAction.ApplyPlayerRelation(hero, 15);
            });
        }

        /// <summary>Walk away from a map meeting, but never use this to slip away from an enemy who caught you.</summary>
        private static void LeaveMapEncounter(Hero hero)
        {
            if (PlayerEncounter.Current == null || Settlement.CurrentSettlement != null || PlayerEncounter.EncounterSettlement != null) return;
            if (PlayerEncounter.EncounteredBattle != null || hero.MapFaction == null || hero.MapFaction.IsAtWarWith(Hero.MainHero.MapFaction)) return;
            if (Campaign.Current.ConversationManager.ConversationParty == PlayerEncounter.EncounteredMobileParty) PlayerEncounter.LeaveEncounter = true;
        }
    }
}
