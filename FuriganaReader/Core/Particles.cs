using System;
using System.Collections.Generic;
using System.Linq;

namespace FuriganaReader.Core;

/// <summary>
/// An example sentence. <see cref="Text"/> is written as normal Japanese; <see cref="Reading"/> is
/// the same sentence in kana with a space between its pieces. In both, the particle the example
/// is about is in [brackets].
/// </summary>
public sealed record ParticleExample(string Text, string Reading, string English)
{
    private (string Text, bool Marked)[]? textParts;
    private ParticleChip[]? chips;

    /// <summary>The sentence split at its [brackets], to draw the particle in gold.</summary>
    public (string Text, bool Marked)[] TextParts => textParts ??= Particles.Split(Text).ToArray();

    /// <summary>The reading's pieces, each with its romaji and whether it is a particle.</summary>
    public ParticleChip[] Chips => chips ??= Reading.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(raw =>
        {
            var piece = raw.Trim('[', ']');
            var marked = raw.StartsWith('[');
            return new ParticleChip(piece, marked, marked || Particles.Set.Contains(piece), Particles.Romanize(piece));
        })
        .ToArray();
}

/// <summary>A piece of an example sentence: its kana, whether it is the particle being taught or another particle, its romaji.</summary>
public sealed record ParticleChip(string Text, bool Marked, bool IsParticle, string Romaji);

/// <summary>
/// A particle: how it is written and read, its job in a few words, an explanation, examples
/// and a drawing of what it does.
/// </summary>
public sealed record Particle(string Kana, string Romaji, string Role, string Explanation, ParticleExample[] Examples)
{
    /// <summary>
    /// The particle's drawing, a whole picture sentence drawn by hand: Pictures/particles/&lt;romaji&gt;.png
    /// (o.png for を, wa.png for は, kara.png for から).
    /// </summary>
    public string PictureFile => Romaji + ".png";
}

/// <summary>
/// The most common particles for the Learn window. Sentences are short and set in the game
/// (adventurers, chocobos, Gridania, potions), so a player can follow each piece.
/// </summary>
public static class Particles
{
    public static readonly Particle[] All =
    [
        new("は", "wa", "Topic",
            "Puts a word in the spotlight as the topic, like \"as for this…\". Everything after it says something about that topic. Written は, read wa.",
            [
                new("わたし[は]冒険者です。", "わたし [は] ぼうけんしゃ です", "I am an adventurer."),
                new("今日[は]ダンジョンに行きます。", "きょう [は] ダンジョン に いきます", "Today, I'm going to a dungeon."),
                new("タンク[は]やりません。", "タンク [は] やりません", "Tank, I don't play (but other roles I do)."),
            ]),
        new("が", "ga", "Subject",
            "Points at who or what does something. Use it when that is the new or important part, like the answer to \"who?\".",
            [
                new("モーグリ[が]います。", "モーグリ [が] います", "There is a moogle."),
                new("だれ[が]タンクですか。", "だれ [が] タンク です か", "Who is the tank?"),
                new("チョコボ[が]走ります。", "チョコボ [が] はしります", "The chocobo runs."),
            ]),
        new("を", "o", "Object",
            "Comes after the thing an action is done to: you drink the potion, you swing the sword. Written を, read o.",
            [
                new("ポーション[を]飲みます。", "ポーション [を] のみます", "I drink a potion."),
                new("剣[を]振ります。", "けん [を] ふります", "I swing a sword."),
                new("森[を]歩きます。", "もり [を] あるきます", "I walk through the forest."),
            ]),
        new("に", "ni", "Target",
            "Points at a target: when something happens (at nine), where you go (to Gridania), where something is (at the inn) or who gets something (to a party member).",
            [
                new("九時[に]集まります。", "くじ [に] あつまります", "We gather at nine."),
                new("グリダニア[に]行きます。", "グリダニア [に] いきます", "I go to Gridania."),
                new("宿屋[に]モーグリがいます。", "やどや [に] モーグリ が います", "There is a moogle at the inn."),
                new("仲間[に]ポーションをあげます。", "なかま [に] ポーション を あげます", "I give a potion to a party member."),
            ]),
        new("で", "de", "Place of action, means",
            "Shows where an action happens (in a dungeon) or what you use to do it (by chocobo, with magic).",
            [
                new("ダンジョン[で]戦います。", "ダンジョン [で] たたかいます", "I fight in a dungeon."),
                new("チョコボ[で]行きます。", "チョコボ [で] いきます", "I go by chocobo."),
                new("魔法[で]倒します。", "まほう [で] たおします", "I defeat it with magic."),
            ]),
        new("へ", "e", "Direction",
            "Shows the direction you head in: toward Ul'dah. Written へ, read e. You can often use に instead.",
            [
                new("ウルダハ[へ]行きます。", "ウルダハ [へ] いきます", "I'm heading to Ul'dah."),
                new("エオルゼア[へ]ようこそ。", "エオルゼア [へ] ようこそ", "Welcome to Eorzea."),
            ]),
        new("と", "to", "And, with",
            "Joins things into a full list (a sword and a shield, nothing else), or shows who you do something with (with your party).",
            [
                new("剣[と]盾を持ちます。", "けん [と] たて を もちます", "I hold a sword and a shield."),
                new("仲間[と]ダンジョンに行きます。", "なかま [と] ダンジョン に いきます", "I go to a dungeon with my party."),
            ]),
        new("も", "mo", "Also, too",
            "Means \"too\" or \"also\". It takes the place of は, が or を. Use it twice for \"both\".",
            [
                new("わたし[も]冒険者です。", "わたし [も] ぼうけんしゃ です", "I'm an adventurer too."),
                new("タンク[も]ヒーラーもできます。", "タンク [も] ヒーラー も できます", "I can play both tank and healer."),
            ]),
        new("の", "no", "Of, 's",
            "Connects two nouns. The first one tells you whose or which: my chocobo, the forest of Gridania.",
            [
                new("わたし[の]チョコボ", "わたし [の] チョコボ", "my chocobo"),
                new("グリダニア[の]森", "グリダニア [の] もり", "the forest of Gridania"),
            ]),
        new("から", "kara", "From, because",
            "Shows where or when something starts: from nine, from Ul'dah. After a sentence it means \"so\" or \"because\".",
            [
                new("九時[から]レイドです。", "くじ [から] レイド です", "The raid starts at nine."),
                new("ウルダハ[から]来ました。", "ウルダハ [から] きました", "I came from Ul'dah."),
                new("雨だ[から]宿屋で休みます。", "あめ だ [から] やどや で やすみます", "It's raining, so I'll rest at the inn."),
            ]),
        new("まで", "made", "Until, as far as",
            "Shows where or when something ends: until five, as far as the aetheryte. Often paired with から.",
            [
                new("五時[まで]ギルを稼ぎます。", "ごじ [まで] ギル を かせぎます", "I'll farm gil until five."),
                new("エーテライト[まで]走ります。", "エーテライト [まで] はしります", "I run as far as the aetheryte."),
            ]),
        new("や", "ya", "And (among others)",
            "Joins a few examples when there are more: potions, ethers and so on. と lists everything, や lists some.",
            [
                new("ポーション[や]エーテルを買いました。", "ポーション [や] エーテル を かいました", "I bought potions, ethers and such."),
            ]),
        new("か", "ka", "Question, or",
            "At the end of a sentence it turns it into a question, like a spoken question mark. Between two nouns it means \"or\".",
            [
                new("タンクです[か]。", "タンク です [か]", "Are you a tank?"),
                new("剣[か]弓", "けん [か] ゆみ", "a sword or a bow"),
            ]),
        new("ね", "ne", "Isn't it?",
            "At the end of a sentence it asks the listener to agree: \"isn't it?\", \"right?\".",
            [
                new("きれいな海です[ね]。", "きれいな うみ です [ね]", "What a beautiful sea, isn't it?"),
            ]),
        new("よ", "yo", "You know",
            "At the end of a sentence it tells the listener something new or important: \"you know\", \"I'm telling you\".",
            [
                new("このポーションはよく効きます[よ]。", "この ポーション は よく ききます [よ]", "This potion works really well, you know."),
                new("蛮神が来ます[よ]。", "ばんしん が きます [よ]", "A primal is coming!"),
            ]),
    ];

    /// <summary>Every particle, for picking out the other particles in an example.</summary>
    public static readonly HashSet<string> Set = new(All.Select(p => p.Kana), StringComparer.Ordinal);

    /// <summary>
    /// A piece of a reading in romaji. The particles written は, へ and を are read wa, e and o.
    /// </summary>
    public static string Romanize(string piece) => piece switch
    {
        "は" => "wa",
        "へ" => "e",
        "を" => "o",
        _ => Kana.Romanize(piece),
    };

    /// <summary>Text split at its [brackets]: (piece, true) for the bracketed part.</summary>
    public static IEnumerable<(string Text, bool Marked)> Split(string text)
    {
        var open = text.IndexOf('[');
        var close = text.IndexOf(']');
        if (open < 0 || close < open)
        {
            yield return (text, false);
            yield break;
        }
        if (open > 0) yield return (text[..open], false);
        yield return (text[(open + 1)..close], true);
        if (close + 1 < text.Length) yield return (text[(close + 1)..], false);
    }

    /// <summary>Every Japanese character the particles use (for building fonts).</summary>
    public static IEnumerable<char> AllCharacters() =>
        All.SelectMany(p => p.Examples.SelectMany(e => e.Text + e.Reading).Concat(p.Explanation).Concat(p.Kana))
           .Where(c => c > 0x2FFF)
           .Distinct();
}
