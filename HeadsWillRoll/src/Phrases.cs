using System;
using System.Collections.Generic;
using System.Linq;

namespace HeadsWillRoll
{
    /// <summary>When a line may be used. A line with several flags needs all of them.</summary>
    [Flags]
    public enum When { Always = 0, Again = 1, Cruel = 2, Kind = 4, Royal = 8 }

    /// <summary>
    /// Every spoken line, with its alternatives. Add your own freely: {VICTIM}, {CULPRIT}, {PLAYER} and {GOLD} are filled in.
    /// Again: this lord has had a head from you before. Cruel and Kind: their nature. Royal: the victim was a ruler.
    /// </summary>
    public class Phrases
    {
        private struct Line
        {
            public string Text;
            public When When;
            public static implicit operator Line(string text) { return new Line { Text = text }; }
        }

        private static Line If(When when, string text) { return new Line { Text = text, When = when }; }

        private static readonly Dictionary<string, Line[]> Pool = new Dictionary<string, Line[]>
        {
            // ---------------------------------------------------------------- the player
            ["present"] = new Line[] {
                "I have something to show you. It is in this sack.",
                "I have brought you something. Mind the sack, it drips.",
                "There is something in this sack you should see.",
                "A word, in private. It concerns what is in this sack.",
                "I carried this sack a long way for you. Look inside.",
                If(When.Again, "I have brought you another sack."),
                If(When.Again, "You remember my last sack? I have a new one.") },
            ["cancel"] = new Line[] {
                "On second thought, never mind.",
                "No. Another time, perhaps.",
                "It will keep. Well, for a while.",
                "Forget it. This is not the moment." },
            ["mine"] = new Line[] {
                "Mine. I took it myself.",
                "My blade, my hand. I make no secret of it.",
                "I did it, and I would do it again.",
                "You are looking at the one who swung the axe.",
                "Mine. It took only the one stroke.",
                "I gave the order and I held the sword." },
            ["frame"] = new Line[] {
                "Not mine. I know who did this, though.",
                "I only found it. But I heard whose work it was.",
                "I had no part in it. Let me tell you who did.",
                "Someone else swung the axe, and I can give you a name.",
                "Do not look at me. The one you want is far from here." },
            ["bury"] = new Line[] {
                "I bring your kin home, to be buried with honour.",
                "{VICTIM} should rest with your family. That is why I came.",
                "No one should lie in a ditch. Take {VICTIM} home.",
                "I ask for nothing. Give {VICTIM} a proper grave.",
                "I thought you would want to say farewell." },
            ["claim_cancel"] = new Line[] {
                "Never mind. Forget you saw it.",
                "I have said too much already. Close the sack.",
                "It does not matter. Let us speak of other things.",
                "I had better take this elsewhere." },
            ["blame_cancel"] = new Line[] {
                "Let me start again.",
                "Wait. Let me think about that.",
                "No, that is not how it was." },
            ["bounty_claim"] = new Line[] {
                "Mine, and I have come for the price on that head.",
                "My work. I believe there was talk of payment.",
                "I took it, and now I would like to be paid for it.",
                "You wanted this head. Here it is. Now, the money." },
            ["bounty_ask"] = new Line[] {
                "Is there a price on anyone's head?",
                "Is there anyone your realm would pay to be rid of?",
                "I am looking for work of the bloody sort. Any names?",
                "Whose head is worth the most to you just now?" },

            // ---------------------------------------------------------------- opening the sack
            ["ask"] = new Line[] {
                "What is that smell? Go on, then. Open it.",
                "Why are there flies around your sack? Show me.",
                "That sack is leaking on my boots. What have you got in there?",
                "I doubt that is a cheese. Open it.",
                "You have an odd look about you. Very well, what is it?",
                "If that is a gift, I have seen better wrapping. Show me.",
                If(When.Again, "Not another one. Go on, whose is it this time?"),
                If(When.Again, "I know that smell by now. Who is it?"),
                If(When.Again, "Other people bring wine, you know. Open it, then."),
                If(When.Again, "Again? You must go through a great many sacks."),
                If(When.Cruel, "Oh, I do hope that is what I think it is. Quickly, open it."),
                If(When.Cruel, "Dripping, is it? Now you have my attention."),
                If(When.Kind, "I have a bad feeling about this. Show me, if you must."),
                If(When.Kind, "Please tell me that is a ham.") },
            ["who"] = new Line[] {
                "That is {VICTIM}! Whose work is this?",
                "By all that is holy. {VICTIM}! Who did this?",
                "I know that face. {VICTIM}. How did you come by this?",
                "{VICTIM}... We spoke not so long ago. Who is responsible?",
                "Well. {VICTIM} has looked better. Who did it?",
                "Is that... it is. {VICTIM}. Explain yourself.",
                If(When.Again, "{VICTIM}, this time. And who should I thank or curse for it?"),
                If(When.Cruel, "{VICTIM}! And such a clean cut. Who is the artist?"),
                If(When.Kind, "Oh, {VICTIM}. You poor soul. Who could do such a thing?"),
                If(When.Royal, "{VICTIM}! You have a ruler's head in a sack! Who dared?"),
                If(When.Royal, "The head that wore a crown... {VICTIM}. Do you know what this means? Who did it?") },
            ["who_known"] = new Line[] {
                "{VICTIM}. I already know whose work that is. Why bring it to me?",
                "There is no need to tell me who did that. I know. What do you want?",
                "So the stories about you and {VICTIM} are true. Well?",
                "{VICTIM}. I heard how it happened, and I heard your name. Speak.",
                "I wondered where that had got to. We both know who took it. So?" },

            // ---------------------------------------------------------------- owning up
            ["kin"] = new Line[] {
                "{VICTIM}... my own blood. You murderer! There will be no peace between us until your head sits where this one does.",
                "You bring me {VICTIM} in a sack, like a turnip? I will see your whole line in the ground!",
                "{VICTIM} was my family. Run, {PLAYER}. Run, and do not stop.",
                "No. No... {VICTIM}! I swear on this blood that you will pay for it with yours.",
                "I shared a table with {VICTIM} since childhood. Now I will share nothing with you but steel.",
                "Remember this day, {PLAYER}. It is the day you began to die.",
                If(When.Again, "Another of mine? Is there no end to your butchery? Then there shall be no end to my vengeance!"),
                If(When.Cruel, "You will beg me for a death as quick as this one, {PLAYER}. I will take my time."),
                If(When.Kind, "I have never wished a death on anyone. You have taught me how. Get out of my sight.") },
            ["kin_war"] = new Line[] {
                "{VICTIM}... my own blood! Run, butcher. I will raise every banner that answers to me, and we are coming for you.",
                "This is not a feud. This is war. For {VICTIM}, I will burn everything you own!",
                "Sound the horns! {VICTIM} will be avenged, though it takes every sword in the realm!",
                "You have killed {VICTIM}, and you have killed the peace with it. To arms!",
                "I will bury {VICTIM} tonight. Tomorrow my armies march for you.",
                If(When.Again, "You have taken too many of us. No more words. War!") },
            ["grief"] = new Line[] {
                "{VICTIM}... You bring me the head of a friend and expect thanks? I shall not forget this.",
                "We drank together, {VICTIM} and I. I will drink alone tonight, and I will think of you.",
                "{VICTIM} once did me a kindness. You have just undone any I owed you.",
                "Leave it with me. And take yourself somewhere I cannot see you.",
                "I would trade ten of you to have {VICTIM} back.",
                "You cannot have known what {VICTIM} was to me. Or perhaps you did. Which is worse?",
                If(When.Again, "Must you kill everyone I care for? This makes it hard to believe in accidents."),
                If(When.Cruel, "I liked {VICTIM}. I like very few people. You should worry about that."),
                If(When.Kind, "I will pray for {VICTIM}. I shall try to pray for you, but not today.") },
            ["grief_war"] = new Line[] {
                "{VICTIM} was dear to me, and you dare lay this at my feet? Then it is war. Get out of my sight while you still can.",
                "A friend of the crown lies in your sack. The crown will answer. Go, before I forget that you came as a guest.",
                "For {VICTIM}, I would fight the whole of Calradia. I shall begin with you.",
                "I had hoped we might be friends, you and I. That hope is in the sack with {VICTIM}. It is war.",
                "Tell your people to bar their gates. They have you to thank for what is coming." },
            ["betrayed"] = new Line[] {
                "{VICTIM} was one of ours! Take care where you show your face from now on.",
                "We fought under the same banner, {VICTIM} and I. You have made an enemy here.",
                "You killed one of our own and came here to boast of it? You are either brave or simple.",
                "{VICTIM} swore the same oath as I did. I will not forget who broke that shield.",
                "I hardly liked {VICTIM}, but {VICTIM} was ours to dislike.",
                If(When.Again, "Yet another of our lords. Do you mean to do away with the whole realm?") },
            ["betrayed_war"] = new Line[] {
                "{VICTIM} was sworn to my realm. Killing one of ours is an act of war, and war is what you shall have.",
                "My vassals kneel to me so that I may protect them. I failed {VICTIM}. I will not fail to answer it. War!",
                "You have cut down a lord of my realm, and you stand in front of me to say so? Then hear my answer: war.",
                "An insult to {VICTIM} is an insult to my throne. My banners will explain the rest to you.",
                If(When.Again, "I let the last one pass. I should not have. This time, it is war.") },
            ["joy"] = new Line[] {
                "Ha! {VICTIM}, and looking better than ever. You have done me a great service, {PLAYER}.",
                "{VICTIM}! Oh, this has quite made my week. Come, let us drink to you.",
                "At last, {VICTIM} has nothing clever to say. I am in your debt.",
                "I have dreamt of this. In the dream there was less dripping. Well done, {PLAYER}!",
                "So much for {VICTIM}. I always said that head was too big for those shoulders.",
                "I will sleep soundly tonight, and it is you I have to thank for it.",
                "Put it down there, where I can see it. No, a little to the left. Perfect.",
                If(When.Again, "You do bring me the nicest things, {PLAYER}."),
                If(When.Again, "Another? At this rate I shall need a bigger shelf."),
                If(When.Cruel, "Did {VICTIM} beg? Tell me there was begging. Tell me everything!"),
                If(When.Cruel, "I shall have a cup made of it. Would you care for the first drink?"),
                If(When.Kind, "I ought not to smile at this. But {VICTIM} caused so much suffering. Thank you."),
                If(When.Royal, "You have ended a reign with one stroke! They will sing of this, {PLAYER}, and I will pay the singers.") },
            ["impressed"] = new Line[] {
                "{VICTIM}, is it? You have a strong stomach. I can respect that.",
                "Most people send a letter. I like your way better.",
                "Clean work. I shall remember not to cross you.",
                "{VICTIM} meant nothing to me. But you, {PLAYER}, are beginning to interest me.",
                "So you are the sort who finishes things. Good. There are too few of us.",
                If(When.Again, "You are making a habit of this. It suits you."),
                If(When.Royal, "You killed a ruler, and you carry the head about in a sack. I think I like you.") },
            ["disgust"] = new Line[] {
                "Merciful heavens. Whatever {VICTIM} did, nobody deserves to be carried about like a cabbage. Leave it. I will see it buried.",
                "Cover that up at once! Have you no shame?",
                "This is how beasts behave, {PLAYER}, not warriors. Give it here.",
                "I have seen a hundred battlefields, and still this turns my stomach. Take your hands off it.",
                "Did you think I would be pleased? I pity you. I pity {VICTIM} more.",
                "There are children in this place! Put it away!",
                If(When.Again, "I hoped the last one had taught you something. It seems not."),
                If(When.Kind, "Somebody will be waiting for {VICTIM} to come home. Did you think of that?") },
            ["indifferent"] = new Line[] {
                "I hardly knew {VICTIM}. I shall have someone get rid of it.",
                "And what am I to do with this? Oh, leave it by the door.",
                "{VICTIM}. Hm. I had thought taller.",
                "How sad. Or not. I honestly could not say. Was there anything else?",
                "You came all this way for that? Give it to the dogs, or the priest. Whoever is nearer.",
                If(When.Again, "Another one that is nothing to do with me. You do know you can simply visit?") },

            // ---------------------------------------------------------------- bounties
            ["bounty_tell"] = new Line[] {
                "There is. {RULER} will pay {GOLD}{GOLD_ICON} for the head of {TARGET} of the {CLAN}. Bring it to any of our clan leaders. The head, mind you, not a story.",
                "{TARGET} of the {CLAN}. {GOLD}{GOLD_ICON}, by order of {RULER}. Any of our clan leaders can pay you, once they have seen the head.",
                "Funny you should ask. {RULER} is offering {GOLD}{GOLD_ICON} for {TARGET} of the {CLAN}. Only the head is needed. Do what you like with the rest.",
                "You have heard, then? {GOLD}{GOLD_ICON} for the head of {TARGET}, of the {CLAN}. {RULER} is quite set on it. Any clan leader of ours will settle up.",
                "If you should happen to meet {TARGET} of the {CLAN}, {RULER} has {GOLD}{GOLD_ICON} for whoever brings the head to one of our clan leaders." },
            ["paid"] = new Line[] {
                "So it is. The likeness is... unmistakable. Here is your money, as promised.",
                "{VICTIM}, no doubt about it. Count it if you like. It is all there.",
                "I had begun to think nobody would manage it. Your gold, and well earned.",
                "Hold it up to the light. Yes, that is {VICTIM}. Pay our friend!",
                "A lot of coin for one head. But then, {VICTIM} was a lot of trouble.",
                If(When.Again, "You again! The treasurer is starting to dread your visits. Here you are."),
                If(When.Royal, "A ruler's ransom for a ruler's head. Take it, before I faint at the sum.") },

            // ---------------------------------------------------------------- blaming somebody else
            ["blame_ask"] = new Line[] {
                "Do you? Then give me a name.",
                "Go on. And choose your next words with care.",
                "Is that so? Who?",
                "I am listening. Who was it?",
                "That is a serious thing to say. Let us hear the name." },
            ["caught_out"] = new Line[] {
                "You lie, and badly. There is blood on your own sleeves! {CULPRIT} will hear of this too. Get out!",
                "{CULPRIT}? {CULPRIT} was nowhere near! It was you! You stood there and lied to my face!",
                "I would have hated you for the killing. For the lie, I despise you. {CULPRIT} shall know what you tried to do.",
                "Only the killer would know that much about it. It was you all along!",
                If(When.Again, "Another head, and always it is somebody else's doing? No, {PLAYER}. It is you. It was always you.") },
            ["caught"] = new Line[] {
                "{CULPRIT}? Do you take me for a fool? This was you. Kill whom you like, but do not lie to me about it.",
                "Your eyes slid away when you said {CULPRIT}. It was you, was it not? Shame on you.",
                "I know {CULPRIT}, and I am starting to know you. That was a lie.",
                "A poor story, poorly told. I will be sure to pass it on to {CULPRIT}.",
                If(When.Again, "Strange how often you just happen to find these. Do not insult me with {CULPRIT}'s name.") },
            ["blame_angry"] = new Line[] {
                "{CULPRIT}... I should have known. That debt will be paid in full. Thank you for telling me.",
                "{CULPRIT} sat at my table! I will not rest until this is answered.",
                "So it was {CULPRIT}. You did right to come to me. Now leave me to my grief, and to my plans.",
                "{CULPRIT}. Yes. It all makes sense now. There will be a reckoning.",
                "I will carve that name into my sword. {CULPRIT}. You have my thanks." },
            ["blame_pleased"] = new Line[] {
                "{CULPRIT} did this? Ha! Then I have misjudged {CULPRIT}. I must send a gift.",
                "Good old {CULPRIT}! I did not think there was such steel in there.",
                "{CULPRIT}, you say? Then I owe {CULPRIT} a drink. Several, in fact.",
                "Well, well. {CULPRIT}. We shall have to become better friends." },
            ["blame_cold"] = new Line[] {
                "{CULPRIT}, you say. An ugly business. I shall remember it.",
                "Then I think a little less of {CULPRIT}. Leave the head. I will see to it.",
                "{CULPRIT}. I see. Well, it is no quarrel of mine.",
                "One hears all sorts about {CULPRIT}. Now one more thing." },

            // ---------------------------------------------------------------- burial
            ["bury_peace"] = new Line[] {
                "You had no need to do this. Enough of us are in the ground already, yours and mine. Let the feud be buried with {VICTIM}.",
                "I have hated you for so long that I am tired of it. {VICTIM} is home. Let it end here.",
                "It takes courage to walk in here with this. More than it takes to kill. Very well, {PLAYER}. Peace.",
                "When I have laid {VICTIM} to rest, I will lay down my sword as well. Go home. It is over.",
                "My children will not inherit this feud. Give me {VICTIM}, and give me your hand." },
            ["bury_soft"] = new Line[] {
                "It changes nothing between our families. But {VICTIM} will lie with our ancestors, and I will not forget that you did this much.",
                "Do not mistake my tears for forgiveness. But I am glad to have {VICTIM} home.",
                "A small decency, after so great a wrong. I will weigh the one against the other.",
                "You may leave here unharmed today. That is my thanks. Do not ask for more.",
                If(When.Again, "You bring us back our dead, one by one. It would be kinder to stop making them.") },
            ["bury_thanks"] = new Line[] {
                "We had feared as much. Thank you for bringing {VICTIM} home. Not many would have troubled.",
                "Not knowing was the worst of it. Now we can mourn. Bless you, {PLAYER}.",
                "You are a rare soul to have done this for strangers. {VICTIM} will be laid beside the old ones.",
                "I had kept a candle lit. I can put it out now. Thank you.",
                If(When.Again, "Again it falls to you to bring us such news. It must weigh on you. Thank you.") },
            ["bury_suspect"] = new Line[] {
                "Wait. This is a clean cut, and that is your own sackcloth. It was you! You dare come here and play the mourner?",
                "And how did you come to find {VICTIM}, out of all the ditches in Calradia? Answer me! You cannot, can you?",
                "I never said how {VICTIM} died. Yet you do not seem at all surprised. Murderer!",
                "Your hands are shaking. That is not sorrow, {PLAYER}. That is guilt!",
                If(When.Again, "Twice now you have 'found' one of ours. Do you think we are blind?") },

            // ---------------------------------------------------------------- messages
            ["taken"] = new Line[] {
                "You wrap the head of {VICTIM} in sackcloth and take it with you.",
                "The head of {VICTIM} goes into a sack. Somebody will want to see this.",
                "You tie the sack shut over {VICTIM}'s last expression.",
                "You pack the head of {VICTIM} away from the food. Your cook insists." },
            ["leak"] = new Line[] {
                "One of your soldiers has been drinking, and boasting of how you beheaded {VICTIM}. Word has reached the {CLAN}.",
                "A deserter sold a story for a hot meal: how you beheaded {VICTIM}. The {CLAN} have heard it.",
                "A washerwoman wondered aloud about the blood. The {CLAN} now know what became of {VICTIM}.",
                "A tavern song about the death of {VICTIM} names you in its third verse. The {CLAN} are not amused." },
            ["leak_captive"] = new Line[] {
                "A captive who saw you behead {VICTIM} has talked. Word has reached the {CLAN}.",
                "One of your prisoners slipped a letter out, telling how {VICTIM} died. It has reached the {CLAN}.",
                "Someone in your chains watched {VICTIM} die, and has told the {CLAN} all about it." }
        };

        private readonly Dictionary<string, string> _current = new Dictionary<string, string>();
        private readonly Dictionary<string, List<string>> _used = new Dictionary<string, List<string>>();
        private readonly Random _random = new Random();

        public static IEnumerable<string> Ids { get { return Pool.Keys; } }

        /// <summary>Start choosing afresh. Until then a line keeps its wording, however often the game asks for it.</summary>
        public void NewRound() { _current.Clear(); }

        /// <summary>A wording that has not been heard yet; once all have been, start over without repeating the last one.</summary>
        public string Pick(string id, When mood)
        {
            List<string> fitting = Pool[id].Where(l => (l.When & ~mood) == 0).Select(l => l.Text).ToList();
            if (_current.TryGetValue(id, out string now) && fitting.Contains(now)) return now;
            if (!_used.TryGetValue(id, out List<string> used)) _used[id] = used = new List<string>();
            List<string> fresh = fitting.Where(t => !used.Contains(t)).ToList();
            if (fresh.Count == 0)
            {
                string last = used.Last();
                used.Clear();
                used.Add(last);
                fresh = fitting.Where(t => t != last).ToList();
            }
            string pick = fresh[_random.Next(fresh.Count)];
            used.Add(pick);
            return _current[id] = pick;
        }
    }
}
