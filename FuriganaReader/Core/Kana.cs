using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace FuriganaReader.Core;

/// <summary>
/// One kana in a chart: the character(s), its romaji, an optional note on how it is read or how
/// to tell it apart, and an optional example word (its kana, how it is usually written, meaning).
/// </summary>
public sealed record KanaInfo(string Kana, string Romaji, string? Note, string? Word, string? Written, string? Meaning)
{
    // Worked out once, when first shown (the romaji tables are only ready after the charts are built).
    private string? otherLabel;
    private string? wordRomaji;
    private string[]? wordParts;

    /// <summary>The same sound in the other script, as a label: "Katakana  ア" for あ, "Hiragana  あ" for ア.</summary>
    public string OtherLabel => otherLabel ??= Kana[0] is >= 'ァ' and <= 'ヶ'
        ? "Hiragana  " + FuriganaReader.Core.Kana.ToHiragana(Kana)
        : "Katakana  " + FuriganaReader.Core.Kana.ToKatakana(Kana);

    /// <summary>The example word in romaji, with its reading when the two differ ("hanadi (hanaji)").</summary>
    public string WordRomaji => wordRomaji ??= Word == null ? string.Empty : FuriganaReader.Core.Kana.RomanizeWithReading(Word);

    /// <summary>
    /// The example word split around this kana (before, kana, after), to draw the kana in gold. A
    /// hiragana chart can show a katakana example (みゅ in ミュージック), so the other script is tried
    /// too. Empty if the kana is not in the word.
    /// </summary>
    public string[] WordParts => wordParts ??= SplitWord();

    private string[] SplitWord()
    {
        if (Word == null) return [];
        foreach (var kana in new[] { Kana, FuriganaReader.Core.Kana.ToKatakana(Kana) })
        {
            var at = Word.IndexOf(kana, StringComparison.Ordinal);
            if (at >= 0) return [Word[..at], kana, Word[(at + kana.Length)..]];
        }
        return [];
    }
}

/// <summary>A kana chart: column and row headings and the cells (null where a sound does not exist).</summary>
public sealed record KanaChart(string Name, string Description, string[] Columns, string[] Rows, KanaInfo?[,] Cells);

/// <summary>
/// The hiragana and katakana charts for the Learn window: basic sounds, voiced sounds (with
/// dakuten and handakuten) and yōon (a kana ending in i with a small ya, yu or yo).
/// Romaji are written the way they are typed (gakkou, koohii), so they match an IME.
/// </summary>
public static class Kana
{
    public static readonly KanaChart[] Hiragana;
    public static readonly KanaChart[] Katakana;

    private static readonly Dictionary<string, string> RomajiOf = new(StringComparer.Ordinal);
    // How a kana is read where that differs from how it is typed (ぢ di is read ji, づ du is read zu).
    private static readonly Dictionary<string, string> ReadAs = new(StringComparer.Ordinal);

    // Basic chart, row by row; "-" is a gap.
    private static readonly string[] BasicRows = ["", "k", "s", "t", "n", "h", "m", "y", "r", "w", ""];
    private static readonly string[] BasicKana =
    [
        "あいうえお", "かきくけこ", "さしすせそ", "たちつてと", "なにぬねの", "はひふへほ",
        "まみむめも", "や-ゆ-よ", "らりるれろ", "わ---を", "ん----",
    ];
    private static readonly string[] BasicRomaji =
    [
        "a i u e o", "ka ki ku ke ko", "sa shi su se so", "ta chi tsu te to", "na ni nu ne no",
        "ha hi fu he ho", "ma mi mu me mo", "ya - yu - yo", "ra ri ru re ro", "wa - - - wo", "n - - - -",
    ];

    private static readonly string[] VoicedRows = ["g", "z", "d", "b", "p"];
    private static readonly string[] VoicedKana = ["がぎぐげご", "ざじずぜぞ", "だぢづでど", "ばびぶべぼ", "ぱぴぷぺぽ"];
    private static readonly string[] VoicedRomaji =
    [
        "ga gi gu ge go", "za ji zu ze zo", "da di(ji) du(zu) de do", "ba bi bu be bo", "pa pi pu pe po",
    ];

    private static readonly string[] CombinedRows = ["k", "sh", "ch", "n", "h", "m", "r", "g", "j", "b", "p"];
    private static readonly string[] CombinedBase = ["き", "し", "ち", "に", "ひ", "み", "り", "ぎ", "じ", "び", "ぴ"];
    private static readonly string[] CombinedRomaji =
    [
        "kya kyu kyo", "sha shu sho", "cha chu cho", "nya nyu nyo", "hya hyu hyo", "mya myu myo",
        "rya ryu ryo", "gya gyu gyo", "ja ju jo", "bya byu byo", "pya pyu pyo",
    ];

    // Notes and example words: kana | note | word | written | meaning (empty = none).
    private static readonly string[] HiraganaExtras =
    [
        "あ|Like the a in \"father\".|あめ|雨|rain",
        "い|Like the ee in \"see\", but short.|いぬ|犬|dog",
        "う|Like the oo in \"food\", short and with relaxed lips.|うみ|海|sea",
        "え|Like the e in \"get\".|えき|駅|station",
        "お|Like the o in \"for\", short.|おちゃ|お茶|green tea",
        "か||かさ|傘|umbrella",
        "き||き|木|tree",
        "く||くち|口|mouth",
        "け||けむり|煙|smoke",
        "こ||こども|子供|child",
        "さ|Looks like a mirror image of ち.|さかな|魚|fish",
        "し|Read shi, not si: s turns into sh before i.|しお|塩|salt",
        "す||すし|寿司|sushi",
        "せ||せんせい|先生|teacher",
        "そ||そら|空|sky",
        "た||たまご|卵|egg",
        "ち|Read chi, not ti. Looks like a mirror image of さ.|ちず|地図|map",
        "つ|Read tsu, like the ts in \"cats\". Written small (っ) it doubles the next consonant instead: きって kitte.|つき|月|moon",
        "て||て|手|hand",
        "と||とり|鳥|bird",
        "な||なつ|夏|summer",
        "に||にく|肉|meat",
        "ぬ|Looks like め; ぬ ends in a loop.|ぬの|布|cloth",
        "ね|ね, れ and わ share their first strokes: ね ends in a loop, れ in a kick, わ in a round curve.|ねこ|猫|cat",
        "の||のり|海苔|nori (dried seaweed)",
        "は|Read ha, but read wa when it is the topic particle: わたしは watashi wa.|はな|花|flower",
        "ひ||ひ|火|fire",
        "ふ|Read fu: a soft sound between f and h, made by blowing through the lips.|ふね|船|boat",
        "へ|Read he, but read e when it is the direction particle: がっこうへ gakkou e.|へや|部屋|room",
        "ほ||ほし|星|star",
        "ま||まど|窓|window",
        "み||みず|水|water",
        "む||むし|虫|insect",
        "め|Looks like ぬ, without the loop.|め|目|eye",
        "も||もり|森|forest",
        "や|Written small (ゃ) after a kana ending in i it makes a combined sound: きゃ kya.|やま|山|mountain",
        "ゆ|Written small (ゅ) it makes combined sounds: きゅ kyu.|ゆき|雪|snow",
        "よ|Written small (ょ) it makes combined sounds: きょ kyo.|よる|夜|night",
        "ら|The r is a light tap of the tongue, somewhere between an English r, l and d.|らいねん|来年|next year",
        "り||りんご||apple",
        "る|Looks like ろ with a loop at the end.|るす|留守|being away from home",
        "れ|See ね: れ ends in a kick.|れきし|歴史|history",
        "ろ|Looks like る without the loop.|ろうそく||candle",
        "わ||わたし|私|I, me",
        "を|Read o (typed wo). Used only as the particle that marks the object of a verb: みずをのむ, drink water.|||",
        "ん|The only kana that is a consonant on its own. It never starts a word but counts as a full beat.|ほん|本|book",
        "が|The two dots (dakuten) voice the sound: か ka becomes が ga.|がっこう|学校|school",
        "ぎ||ぎんこう|銀行|bank",
        "ぐ||ぐあい|具合|condition, how something is going",
        "げ||げんき|元気|well, full of energy",
        "ご||ごはん|ご飯|cooked rice, a meal",
        "ざ||ざっし|雑誌|magazine",
        "じ||じかん|時間|time",
        "ず||ずっと||the whole time; by far",
        "ぜ||ぜんぶ|全部|all, everything",
        "ぞ||ぞう|象|elephant",
        "だ||だいがく|大学|university",
        "ぢ|Typed di, but read ji, the same sound as じ. Rare: used mainly where ち becomes voiced in a compound, like はな + ち.|はなぢ|鼻血|nosebleed",
        "づ|Typed du, but read zu, the same sound as ず. Rare: used mainly where つ becomes voiced, like つ + つく.|つづく|続く|to continue",
        "で||でんわ|電話|telephone",
        "ど||どこ||where",
        "ば||ばんごはん|晩ご飯|dinner",
        "び||びょういん|病院|hospital",
        "ぶ||ぶどう||grapes",
        "べ||べんきょう|勉強|study",
        "ぼ||ぼうし|帽子|hat",
        "ぱ|The small circle (handakuten) turns the h sounds into p: は ha becomes ぱ pa.|かんぱい|乾杯|cheers!",
        "ぴ||えんぴつ|鉛筆|pencil",
        "ぷ||てんぷら|天ぷら|tempura",
        "ぺ||ぺこぺこ||starving (very hungry)",
        "ぽ||さんぽ|散歩|a walk, a stroll",
        "きゃ|A kana ending in i plus a small ゃ, ゅ or ょ is one beat: き + ゃ = きゃ kya. Full-size きや is two beats, ki-ya.|きゃく|客|guest, customer",
        "きゅ||きゅう|九|nine",
        "きょ||きょう|今日|today",
        "しゃ|The sh sounds: しゃ sha, しゅ shu, しょ sho.|しゃしん|写真|photo",
        "しゅ||しゅくだい|宿題|homework",
        "しょ||しょくじ|食事|meal",
        "ちゃ|The ch sounds: ちゃ cha, ちゅ chu, ちょ cho.|おちゃ|お茶|green tea",
        "ちゅ||ちゅうい|注意|caution, attention",
        "ちょ||ちょっと||a little; just a moment",
        "にゃ||こんにゃく||konjac (a firm jelly food)",
        "にゅ||ぎゅうにゅう|牛乳|milk",
        "にょ||にょろにょろ||wriggling, slithering (like a snake)",
        "ひゃ||ひゃく|百|hundred",
        "ひゅ||ひゅうひゅう||whistling (of the wind)",
        "ひょ||ひょう|表|chart, table",
        "みゃ||みゃく|脈|pulse",
        "みゅ|Almost only found in words from other languages, which are written in katakana.|ミュージック||music",
        "みょ||みょうじ|名字|family name",
        "りゃ||りゃく|略|abbreviation",
        "りゅ||りゅう|竜|dragon",
        "りょ||りょこう|旅行|trip, travel",
        "ぎゃ||ぎゃく|逆|reverse, opposite",
        "ぎゅ||ぎゅうにゅう|牛乳|milk",
        "ぎょ||きんぎょ|金魚|goldfish",
        "じゃ|The j sounds: じゃ ja, じゅ ju, じょ jo.|じゃあ||well then",
        "じゅ||じゅぎょう|授業|class, lesson",
        "じょ||じょうず|上手|skilled, good at",
        "びゃ||さんびゃく|三百|three hundred",
        "びゅ||びゅうびゅう||howling (of a strong wind)",
        "びょ||びょういん|病院|hospital",
        "ぴゃ||はっぴゃく|八百|eight hundred",
        "ぴゅ||ぴゅっと||with a quick squirt or dash",
        "ぴょ||はっぴょう|発表|presentation, announcement",
    ];

    private static readonly string[] KatakanaExtras =
    [
        "ア|Katakana is used mostly for words borrowed from other languages, foreign names and sound effects. A long vowel is written with a bar: コーヒー koohii.|アイス||ice cream",
        "イ||インク||ink",
        "ウ||ウール||wool",
        "エ||エアコン||air conditioner",
        "オ||オレンジ||orange",
        "カ||カメラ||camera",
        "キ||キロ||kilo (kilogram, kilometre)",
        "ク||クラス||class",
        "ケ||ケーキ||cake",
        "コ||コーヒー||coffee",
        "サ||サラダ||salad",
        "シ|Easy to mix up with ツ (tsu): シ's short strokes lie flatter and its long stroke sweeps up from the bottom; ツ's stand upright and its long stroke comes down from the top.|シール||sticker",
        "ス||スープ||soup",
        "セ||セーター||sweater",
        "ソ|Easy to mix up with ン (n): ソ's short stroke stands upright and its long stroke comes down from the top; ン's short stroke lies flat and its long stroke sweeps up.|ソース||sauce",
        "タ||タクシー||taxi",
        "チ||チーズ||cheese",
        "ツ|See シ: ツ's short strokes stand upright and its long stroke comes down from the top.|ツアー||tour",
        "テ||テレビ||television",
        "ト||トマト||tomato",
        "ナ||ナイフ||knife",
        "ニ||テニス||tennis",
        "ヌ||カヌー||canoe",
        "ネ||ネクタイ||necktie",
        "ノ||ノート||notebook",
        "ハ||ハンバーガー||hamburger",
        "ヒ||ヒーター||heater",
        "フ||フルーツ||fruit",
        "ヘ|Looks almost the same as the hiragana へ.|ヘリコプター||helicopter",
        "ホ||ホテル||hotel",
        "マ||マスク||mask",
        "ミ||ミルク||milk",
        "ム||ハム||ham",
        "メ||メール||email",
        "モ||モデル||model",
        "ヤ||タイヤ||tyre",
        "ユ||ユーロ||euro",
        "ヨ||ヨット||yacht",
        "ラ||ラジオ||radio",
        "リ||リボン||ribbon",
        "ル||ルール||rule",
        "レ||レモン||lemon",
        "ロ||ロボット||robot",
        "ワ||ワイン||wine",
        "ヲ|Almost never used: the particle is written in hiragana, を.|||",
        "ン|See ソ: ン's short stroke lies flat and its long stroke sweeps up.|ラーメン||ramen",
        "ガ||ガス||gas",
        "ギ||ギター||guitar",
        "グ||グラス||glass (for drinking)",
        "ゲ||ゲーム||game",
        "ゴ||ゴルフ||golf",
        "ザ||ピザ||pizza",
        "ジ||ジム||gym",
        "ズ||ズボン||trousers",
        "ゼ||ゼロ||zero",
        "ゾ||ゾーン||zone",
        "ダ||ダンス||dance",
        "ヂ|Typed di, but read ji, the same sound as ジ. Very rare.|||",
        "ヅ|Typed du, but read zu, the same sound as ズ. Very rare.|||",
        "デ||デパート||department store",
        "ド||ドア||door",
        "バ||バス||bus",
        "ビ||ビル||building",
        "ブ||ブーツ||boots",
        "ベ||ベッド||bed",
        "ボ||ボール||ball",
        "パ||パン||bread",
        "ピ||ピアノ||piano",
        "プ||プール||swimming pool",
        "ペ||ペン||pen",
        "ポ||ポスト||mailbox",
        "キャ|A kana ending in i plus a small ャ, ュ or ョ is one beat, as in hiragana.|キャンプ||camping, camp",
        "キュ||バーベキュー||barbecue",
        "キョ||キョロキョロ||looking around restlessly",
        "シャ||シャツ||shirt",
        "シュ||シューズ||shoes",
        "ショ||ショップ||shop",
        "チャ||チャンス||chance",
        "チュ||チューリップ||tulip",
        "チョ||チョコレート||chocolate",
        "ニャ||ニャー||meow",
        "ニュ||ニュース||news",
        "ニョ||ニョッキ||gnocchi",
        "ヒャ||ヒャッホー||woo-hoo!",
        "ヒュ||ヒューズ||fuse",
        "ヒョ||ヒョウ||leopard (animal names are often written in katakana)",
        "ミャ||ミャンマー||Myanmar",
        "ミュ||ミュージック||music",
        "ミョ||ミョウガ||myoga ginger (a plant)",
        "リャ||リャマ||llama",
        "リュ||リュック||backpack",
        "リョ||マトリョーシカ||matryoshka (Russian nesting doll)",
        "ギャ||ギャラリー||gallery",
        "ギュ||ギュッと||tightly (a squeeze)",
        "ギョ||ギョーザ||gyoza (dumplings)",
        "ジャ||ジャム||jam",
        "ジュ||ジュース||juice",
        "ジョ||ジョギング||jogging",
        "ビャ||ビャクダン||sandalwood",
        "ビュ||ビュー||view",
        "ビョ||ビョーン||boing (a springy bounce)",
        "ピャ|Very rare: found only in a few sound effects and foreign names.|||",
        "ピュ||コンピューター||computer",
        "ピョ||ピョンピョン||hopping (like a rabbit)",
    ];

    static Kana()
    {
        var hiraExtras = ParseExtras(HiraganaExtras);
        var kataExtras = ParseExtras(KatakanaExtras);

        Hiragana = BuildCharts(s => s, hiraExtras);
        Katakana = BuildCharts(ToKatakana, kataExtras);

        foreach (var chart in Hiragana.Concat(Katakana))
            foreach (var cell in chart.Cells)
                if (cell != null)
                {
                    var parts = cell.Romaji.Split(' ');
                    RomajiOf[cell.Kana] = parts[0];
                    if (parts.Length > 1) ReadAs[cell.Kana] = parts[1].Trim('(', ')');
                }
    }

    private static Dictionary<string, string?[]> ParseExtras(string[] lines)
    {
        var map = new Dictionary<string, string?[]>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var parts = line.Split('|');
            map[parts[0]] = parts.Skip(1).Select(p => p.Length == 0 ? null : p).ToArray();
        }
        return map;
    }

    private static KanaChart[] BuildCharts(Func<string, string> script, Dictionary<string, string?[]> extras)
    {
        KanaInfo? Cell(string kana, string romaji)
        {
            if (kana == "-" || romaji == "-") return null;
            kana = script(kana);
            extras.TryGetValue(kana, out var e);
            return new KanaInfo(kana, romaji, e?[0], e?[1], e?[2], e?[3]);
        }

        var basic = new KanaInfo?[BasicKana.Length, 5];
        for (var r = 0; r < BasicKana.Length; r++)
        {
            var romaji = BasicRomaji[r].Split(' ');
            for (var c = 0; c < 5; c++) basic[r, c] = Cell(BasicKana[r][c].ToString(), romaji[c]);
        }

        var voiced = new KanaInfo?[VoicedKana.Length, 5];
        for (var r = 0; r < VoicedKana.Length; r++)
        {
            var romaji = VoicedRomaji[r].Split(' ');
            // ぢ and づ: typed di and du, read ji and zu ("di (ji)").
            for (var c = 0; c < 5; c++) voiced[r, c] = Cell(VoicedKana[r][c].ToString(), romaji[c].Replace("(", " ("));
        }

        var combined = new KanaInfo?[CombinedBase.Length, 3];
        for (var r = 0; r < CombinedBase.Length; r++)
        {
            var romaji = CombinedRomaji[r].Split(' ');
            for (var c = 0; c < 3; c++) combined[r, c] = Cell(CombinedBase[r] + "ゃゅょ"[c], romaji[c]);
        }

        return
        [
            new KanaChart("Gojūon", "Gojūon (五十音, \"fifty sounds\") is the basic chart. Read it the way Japanese is written: each column top to bottom, starting from the right. The consonant is on top, the vowels down the side.",
                ["a", "i", "u", "e", "o"], BasicRows, basic),
            new KanaChart("Dakuten", "Dakuten (濁点, \"muddy mark\") is the two dots: they make a sound voiced, so your voice hums through it (か ka → が ga). Handakuten (半濁点, \"half-muddy mark\") is the small circle: it turns h into p, with your lips pressed together (は ha → ぱ pa).",
                ["a", "i", "u", "e", "o"], VoicedRows, voiced),
            new KanaChart("Yōon", "Yōon (拗音, \"contracted sounds\") is a kana ending in i plus a small ya, yu or yo, squeezed into one beat: き + ゃ = きゃ kya.",
                ["ya", "yu", "yo"], CombinedRows, combined),
        ];
    }

    /// <summary>Hiragana turned into katakana (other characters are kept).</summary>
    public static string ToKatakana(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text) sb.Append(ch is >= 'ぁ' and <= 'ゖ' ? (char)(ch + 0x60) : ch);
        return sb.ToString();
    }

    /// <summary>Katakana turned into hiragana (other characters are kept).</summary>
    public static string ToHiragana(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text) sb.Append(ch is >= 'ァ' and <= 'ヶ' ? (char)(ch - 0x60) : ch);
        return sb.ToString();
    }

    private const string SmallVowels = "ぁぃぅぇぉァィゥェォ";

    /// <summary>
    /// A kana word in romaji, the way it is typed: a small tsu doubles the next consonant
    /// (きって kitte), the long-vowel bar repeats the vowel (コーヒー koohii), ん before a vowel
    /// or y is written n'.
    /// </summary>
    /// <summary>
    /// The word in romaji as it is typed, followed by how it is read in brackets when the two
    /// differ (はなぢ: "hanadi (hanaji)").
    /// </summary>
    public static string RomanizeWithReading(string word)
    {
        var typed = Romanize(word);
        var read = Romanize(word, true);
        return typed == read ? typed : $"{typed} ({read})";
    }

    public static string Romanize(string word, bool asRead = false)
    {
        var sb = new StringBuilder();
        var doubleNext = false;
        for (var i = 0; i < word.Length; i++)
        {
            var ch = word[i];
            if (ch is 'っ' or 'ッ') { doubleNext = true; continue; }

            if (ch == 'ー')
            {
                for (var j = sb.Length - 1; j >= 0; j--)
                    if ("aiueo".IndexOf(sb[j]) >= 0) { sb.Append(sb[j]); break; }
                continue;
            }

            var small = SmallVowels.IndexOf(ch);
            if (small >= 0)
            {
                if (sb.Length > 0 && "aiueo".IndexOf(sb[^1]) >= 0) sb.Length--;
                sb.Append("aiueo"[small % 5]);
                continue;
            }

            string? romaji = null;
            if (i + 1 < word.Length && RomajiOf.TryGetValue(word.Substring(i, 2), out var pair))
            {
                romaji = pair;
                i++;
            }
            else if (!RomajiOf.TryGetValue(ch.ToString(), out romaji))
            {
                sb.Append(ch);
                continue;
            }
            else if (asRead && ReadAs.TryGetValue(ch.ToString(), out var read))
            {
                romaji = read;
            }

            if (doubleNext)
            {
                sb.Append(romaji.StartsWith("ch", StringComparison.Ordinal) ? 't' : romaji[0]);
                doubleNext = false;
            }

            if (romaji == "n" && i + 1 < word.Length &&
                RomajiOf.TryGetValue(word[i + 1].ToString(), out var next) && "aiueoy".IndexOf(next[0]) >= 0)
                romaji = "n'";

            sb.Append(romaji);
        }
        return sb.ToString();
    }

    /// <summary>Every character used by the charts and example words (for building fonts).</summary>
    public static IEnumerable<char> AllCharacters()
    {
        var set = new SortedSet<char>();
        for (var ch = '\u3041'; ch <= '\u30FC'; ch++) set.Add(ch);
        foreach (var chart in Hiragana.Concat(Katakana))
        {
            foreach (var ch in chart.Description)
                if (ch > 0x2FFF) set.Add(ch);
            foreach (var cell in chart.Cells)
                if (cell != null)
                    foreach (var text in new[] { cell.Word, cell.Written, cell.Note })
                        if (text != null)
                            foreach (var ch in text)
                                if (ch > 0x2FFF) set.Add(ch);
        }
        return set;
    }
}
