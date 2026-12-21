using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.Windowing;

namespace FuriganaReader.Windows;

/// <summary>What a study guideline is about.</summary>
public enum StudySubject
{
    Radicals,
    Kanji,
}

/// <summary>
/// A study guideline: a short read with background on one part of the language, opened from the
/// window that teaches it (the Radicals window, the Kanji List).
/// </summary>
public class StudyGuideWindow : Window, IDisposable
{
    private const float KanjiTile = 46f;

    // Radicals and the kind of kanji they make: the radical, what it means, and four kanji with it.
    private static readonly (string Radical, string Meaning, (string Kanji, string Meaning)[] Kanji)[] ClueExamples =
    [
        ("氵", "water", [("海", "sea"), ("池", "pond"), ("泳", "swim"), ("洗", "wash")]),
        ("木", "tree, wood", [("林", "grove"), ("森", "forest"), ("机", "desk"), ("板", "board")]),
        ("言", "words", [("話", "talk"), ("語", "language"), ("読", "read"), ("記", "write down")]),
        ("亻", "person", [("休", "rest"), ("体", "body"), ("住", "live"), ("作", "make")]),
    ];

    // The seven places a radical takes, with radicals that sit there.
    private static readonly (string Position, string Name, string Where, string Radicals)[] Places =
    [
        ("hen", "へん  hen", "On the left", "亻  氵  扌  木  言"),
        ("tsukuri", "つくり  tsukuri", "On the right", "刂  攵  頁  力"),
        ("kanmuri", "かんむり  kanmuri", "On top", "宀  艹  ⺮  雨"),
        ("ashi", "あし  ashi", "At the bottom", "心  灬  儿  皿"),
        ("tare", "たれ  tare", "Hanging over the top and left", "广  厂  疒  尸"),
        ("nyou", "にょう  nyou", "Wrapping the left and bottom", "辶  廴  走"),
        ("kunigamae", "かまえ  kamae", "Around the outside, fully or partly", "囗  門  匚  勹"),
    ];

    // ---- The kanji guideline ----

    private const string KanjiNote =
        "Think of this as a little side reading. It's not a lesson you have to follow, just some background on " +
        "where kanji come from and a few tricks that make new ones a lot less scary. Take what helps and skip the rest.";

    private const string ComponentsText1 =
        "Most kanji aren't one big drawing. They're put together from smaller pieces, and a lot of those pieces " +
        "are kanji you'll meet on their own too. One piece is the radical, which tells you roughly what the kanji " +
        "is about. The rest fill in the details, and very often they hint at how it's pronounced.";

    private const string ComponentsText2 =
        "Don't expect every piece to make sense on its own, though. Plenty of pieces were picked for their sound, " +
        "not their meaning, and meanings have drifted a lot over the centuries. Treat the pieces as hints, not " +
        "as a math problem that adds up to the answer.";

    // The four kinds of kanji: an example kanji for its tile, kind, Japanese term, how it works, examples.
    private static readonly (string Tile, string Kind, string Term, string How, string Example)[] Kinds =
    [
        ("木", "Pictographs", "象形文字  shoukei", "A simple drawing of the thing itself. Many of these are radicals too.",
            "木 tree, 山 mountain, 口 mouth"),
        ("上", "Simple ideographs", "指事文字  shiji", "An idea you can't draw, shown with a few lines or a mark.",
            "上 up, 下 down, 本 root (a tree with a mark at its base)"),
        ("休", "Compound ideographs", "会意文字  kaii", "Pieces whose meanings team up to make a new idea.",
            "休 rest: 亻 person + 木 tree, a person leaning on a tree"),
        ("清", "Phono-semantic", "形声文字  keisei", "One piece hints at the meaning (usually the radical), the other at the sound (the on'yomi).",
            "清 pure: 氵 water (meaning) + 青 sei (sound)"),
    ];

    private const string PhonoSemanticText =
        "Here's the good news: most kanji, somewhere around 80 to 85 percent, work this way. One piece hints at " +
        "the meaning, the other at the sound. Take 晴 (clear weather), 清 (pure), 精 (spirit) and 静 (quiet). " +
        "They all have 青 in them, and they're all read セイ (sei).";

    private const string StoryNotice =
        "So when a new kanji shows up, try not to invent a story for every single stroke. Split it in two first: " +
        "the radical tells you what it's about, and the other half is often your best guess at the reading.";

    // Finding a kanji's meaning: a step, what to do, and examples.
    private static readonly (string Title, string Body, string[] Points)[] ReadSteps =
    [
        ("Find the radical",
            "Check the left side, the top, or the outside first. That's where the radical usually hides. Then ask " +
            "yourself what it's roughly about: water? feelings? metal? moving around?", []),
        ("Look at what's left",
            "Cover the radical with your finger and look at the rest. Do you know that piece from somewhere?",
            [
                "If it's a sound piece, other kanji with it often share the reading. 寺 (ジ) shows up in 時, 持 and 侍, and they're all read ジ.",
                "If it's not, put its meaning together with the radical's. 男 (man) is 田 rice field + 力 strength.",
            ]),
        ("Watch out for disguises",
            "Radicals change shape when they get squeezed into a kanji, and a few look almost the same. 月 can be " +
            "the moon or a month, but on the left it's usually about the body (it comes from 肉, meat): 腕 arm, 胃 stomach.", []),
        ("Still stuck? Let the list find it",
            "Hit the 部 Radicals button next to the search in the Kanji List, click the pieces you can see, and " +
            "it'll find the kanji for you. No reading or meaning needed.", []),
    ];

    // ---- Worked example: the water radical ----

    // Its shapes: the shape, where it sits, its strokes.
    private static readonly (string Shape, string Where, string Strokes)[] WaterForms =
    [
        ("水", "On its own", "4 strokes"),
        ("氵", "On the left", "3 strokes"),
        ("氺", "At the bottom", "5 strokes"),
    ];

    private const string WaterOrigin =
        "It started as a drawing of flowing water. When it gets squeezed onto the left side of a kanji, it shrinks down to three drops: 氵.";

    private const string WaterRoleIntro =
        "When you see 氵 on the left, the kanji almost always has something to do with liquid:";

    private static readonly (string Title, string Body)[] WaterRoles =
    [
        ("Water itself", "rivers, seas, lakes, waves"),
        ("Things done with liquid", "washing, swimming, pouring, dissolving"),
        ("Things that flow or fade", "clear, pure, fading, leaking"),
    ];

    // Kanji to remember it by: the kanji, its pieces, its meaning, its readings.
    private static readonly (string Kanji, string Pieces, string Meaning, string Readings)[] WaterKanji =
    [
        ("海", "氵 water + 毎 every", "sea, ocean", "カイ kai  ·  うみ umi"),
        ("泳", "氵 water + 永 eternal", "swim", "エイ ei  ·  およぐ oyogu"),
        ("洗", "氵 water + 先 ahead", "wash", "セン sen  ·  あらう arau"),
        ("消", "氵 water + 肖 resemble", "put out, erase", "ショウ shou  ·  けす kesu"),
    ];

    private const string GoldenRule =
        "The golden rule: 氵 tells you what the kanji is about, not how to say it. Want to guess the " +
        "on'yomi? Cover the 氵 and read the right side.";

    // More kanji with the same sound piece, all read カ: the kanji, its pieces, its meaning.
    private static readonly (string Kanji, string Pieces, string Meaning)[] KaFamily =
    [
        ("何", "亻 person + 可", "what"),
        ("歌", "哥 + 欠 yawn", "song"),
        ("荷", "艹 grass + 何", "cargo, luggage"),
    ];

    private const string LookAlike =
        "Careful with this look-alike: three drops (氵, さんずい) is water, but two drops (冫, にすい) is ice. " +
        "You'll find the two-drop one in cold things, like 冷 (cold) and 凍 (freeze).";

    // The limits of guessing readings.
    private static readonly (string Title, string Body)[] Caveats =
    [
        ("It only helps with the on'yomi.", "The Japanese readings (kun'yomi) can't be guessed from the pieces. Those you pick up from the words they're used in."),
        ("Sounds have drifted.", "Kanji came over from China more than 1,500 years ago, and the sounds shifted along the way. 工 コウ turns up in 紅 コウ/ク and 空 クウ, and 寺 ジ in 詩 シ and 時 ジ. So listen for close cousins, like こう/ごう, せい/しょう or かん/げん."),
        ("Some kanji have no sound piece at all.", "Drawings like 山 (mountain) and combined ideas like 休 (rest) don't carry a sound hint. Those readings you just have to learn."),
    ];

    private static IEnumerable<char> KanjiGuideCharacters() =>
        string.Concat(KanjiNote, ComponentsText1, ComponentsText2, PhonoSemanticText, StoryNotice)
            .Concat(Kinds.SelectMany(k => k.Tile + k.Kind + k.Term + k.How + k.Example))
            .Concat(ReadSteps.SelectMany(st => st.Title + st.Body + string.Concat(st.Points)))
            .Concat(Caveats.SelectMany(c => c.Title + c.Body))
            .Concat(WaterForms.SelectMany(f => f.Shape))
            .Concat(string.Concat(WaterOrigin, WaterRoleIntro, GoldenRule, LookAlike, "河可カさんずい→"))
            .Concat(WaterKanji.SelectMany(k => k.Kanji + k.Pieces + k.Readings))
            .Concat(KaFamily.SelectMany(k => k.Kanji + k.Pieces));

    private readonly Plugin plugin;
    private readonly StudySubject subject;
    private readonly IFontAtlas atlas;
    private IFontHandle? textFont;
    private IFontHandle? kanjiFont;
    private IFontHandle? bigFont;

    public StudyGuideWindow(Plugin plugin, StudySubject subject)
        : base($"Study Guideline: {subject}###FuriganaStudyGuide{subject}")
    {
        this.plugin = plugin;
        this.subject = subject;
        Size = new Vector2(subject == StudySubject.Kanji ? 780f : 720f, 680f);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(560f, 400f), MaximumSize = new Vector2(1200f, 1400f) };
        atlas = JapaneseFonts.NewAtlas($"FuriganaStudyGuide{subject}");
    }

    public void Dispose() => atlas.Dispose();

    public override void PreDraw() => Theme.Push();

    public override void PostDraw() => Theme.Pop();

    public override void Draw()
    {
        if (textFont == null)
        {
            // Every Japanese character the guideline shows.
            var chars = ClueExamples.SelectMany(e => e.Radical + string.Concat(e.Kanji.Select(k => k.Kanji)))
                .Concat(Places.SelectMany(p => p.Name + p.Radicals))
                .Concat("氵言水心忄")   // in the paragraphs
                .Concat(KanjiGuideCharacters());
            var ranges = JapaneseFonts.Ranges(JapaneseFonts.LatinAndPunctuation, chars);
            textFont = JapaneseFonts.Noto(atlas, 17f, ranges);
            kanjiFont = JapaneseFonts.Noto(atlas, 26f, ranges);
            bigFont = JapaneseFonts.Noto(atlas, 40f, ranges);
        }

        using (Theme.HeaderFont?.Push())
            ImGui.TextUnformatted($"Study Guideline: {subject}");
        ImGui.Dummy(new Vector2(0f, 4f));

        Theme.PanelBegin("##guide", ImGui.GetContentRegionAvail(), scroll: true, padding: new Vector2(20f, 16f));
        using (textFont.PushIfReady())
        {
            if (subject == StudySubject.Kanji)
            {
                DrawKanjiGuide();
            }
            else
            {
                Box("This guideline is extra information about radicals. It is here to give you a broad idea of " +
                    "what radicals are and how kanji use them. You don't need it to use the Radicals list, " +
                    "but it makes the list easier to understand.");
                DrawClues();
                DrawPlaces();
                DrawWhereToStart();
                DrawNext();
            }
        }
        Theme.PanelEnd();
    }

    // The kanji guideline: what kanji are made of, the four kinds, and how to read one.
    private void DrawKanjiGuide()
    {
        Intro(KanjiNote);

        Heading("What a kanji is made of");
        Paragraph(ComponentsText1);
        Paragraph(ComponentsText2);

        Heading("The four kinds of kanji");
        DrawKinds();

        Heading("Most kanji hint at their own sound");
        Paragraph(PhonoSemanticText);
        Callout(StoryNotice, gold: true);

        Heading("How to decode a new kanji");
        NumberedTips(ReadSteps);

        DrawWaterExample();

        Heading("Watch out when guessing readings");
        Notes(Caveats);

        Heading("See also");
        Paragraph("Want to know more about the radicals themselves and where they like to sit in a kanji? The radicals guideline covers that.");
        if (Theme.Button("Open the radicals guideline")) plugin.ToggleStudyGuide(StudySubject.Radicals);
        ImGui.Dummy(new Vector2(0f, 8f));
    }

    // One radical worked through: its shapes and origin, what it means, kanji to remember it by,
    // and how to guess a reading with it (河, then the kanji that share its sound piece).
    private void DrawWaterExample()
    {
        Heading("Let's try one: the water radical");

        // Its shapes as tiles, each with where it sits and its strokes under it.
        // Each in a column of its own, the tile and its labels centred in it.
        const float column = 120f;
        var start = ImGui.GetCursorPos();
        ImGui.Dummy(new Vector2(0f, 2f));
        start.Y += 2f;
        for (var i = 0; i < WaterForms.Length; i++)
        {
            var (shape, where, strokes) = WaterForms[i];
            var x = start.X + i * column;
            ImGui.SetCursorPos(new Vector2(x + (column - KanjiTile) / 2f, start.Y));
            Tile(shape);
            ImGui.SetCursorPos(new Vector2(x + (column - ImGui.CalcTextSize(where).X) / 2f, start.Y + KanjiTile + 4f));
            ImGui.TextUnformatted(where);
            ImGui.SetCursorPos(new Vector2(x + (column - ImGui.CalcTextSize(strokes).X) / 2f, ImGui.GetCursorPosY()));
            ImGui.TextColored(Theme.TextDim, strokes);
        }

        // Where it usually sits, with the position icon, beside the tiles and level with them.
        const float icon = 40f;
        var right = new Vector2(start.X + WaterForms.Length * column + 20f, start.Y + (KanjiTile - icon) / 2f);
        ImGui.SetCursorPos(right);
        PositionIcon.Draw(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), icon, "hen");
        ImGui.SetCursorPos(right + new Vector2(icon + 12f, 0f));
        ImGui.TextColored(Theme.Accent, "さんずい  sanzui");
        ImGui.SetCursorPos(right + new Vector2(icon + 12f, ImGui.GetTextLineHeightWithSpacing()));
        ImGui.TextColored(Theme.TextDim, "Usually on the left");

        ImGui.SetCursorPos(new Vector2(start.X, start.Y + KanjiTile + 2f * ImGui.GetTextLineHeightWithSpacing() + 12f));
        Paragraph(WaterOrigin);

        SubHeading("What it tells you");
        Paragraph(WaterRoleIntro);
        Bullets(WaterRoles);

        SubHeading("A few kanji to remember it by");
        DrawWaterKanji();

        Callout(GoldenRule, gold: true);

        SubHeading("Reading 河 (river) step by step");
        DrawRiver();

        SubHeading("Same sound piece, same reading");
        Paragraph("And once you know 可 is カ, you get these for free:");
        DrawKaFamily();

        Callout(LookAlike, gold: false);
    }

    // The kanji to remember water by, two to a row: the tile, then its meaning and readings, and its pieces.
    private void DrawWaterKanji()
    {
        ImGui.Dummy(new Vector2(0f, 4f));
        var origin = ImGui.GetCursorPos();
        var column = ImGui.GetContentRegionAvail().X / 2f;
        var line = ImGui.GetTextLineHeightWithSpacing();
        var rowHeight = Math.Max(KanjiTile, 3f * line) + 12f;

        for (var i = 0; i < WaterKanji.Length; i++)
        {
            var (kanji, pieces, meaning, readings) = WaterKanji[i];
            var start = origin + new Vector2(i % 2 * column, i / 2 * rowHeight);
            ImGui.SetCursorPos(start);
            Tile(kanji);

            var x = start.X + KanjiTile + 14f;
            var y = start.Y + (KanjiTile - 3f * line) / 2f;
            ImGui.SetCursorPos(new Vector2(x, y));
            ImGui.TextUnformatted(meaning);
            ImGui.SetCursorPos(new Vector2(x, y + line));
            ImGui.TextColored(Theme.Accent, readings);
            ImGui.SetCursorPos(new Vector2(x, y + 2f * line));
            ImGui.TextColored(Theme.TextDim, pieces);
        }

        ImGui.SetCursorPos(origin + new Vector2(0f, (WaterKanji.Length + 1) / 2 * rowHeight));
        ImGui.Dummy(new Vector2(1f, 0f));
    }

    // 河 taken apart as a little sum: 河 = 氵 (the meaning) + 可 (the sound), so it's read カ.
    private void DrawRiver()
    {
        ImGui.Dummy(new Vector2(0f, 4f));
        var start = ImGui.GetCursorPos();
        var line = ImGui.GetTextLineHeightWithSpacing();
        var x = start.X;

        void Piece(string kanji, string top, string bottom, Vector4 topColor)
        {
            // The labels can be wider than the tile: the tile sits in the middle of them.
            var width = Math.Max(KanjiTile, Math.Max(ImGui.CalcTextSize(top).X, ImGui.CalcTextSize(bottom).X));
            var tileX = x + (width - KanjiTile) / 2f;
            ImGui.SetCursorPos(new Vector2(tileX, start.Y));
            Tile(kanji);
            var centre = tileX + KanjiTile / 2f;
            ImGui.SetCursorPos(new Vector2(centre - ImGui.CalcTextSize(top).X / 2f, start.Y + KanjiTile + 4f));
            ImGui.TextColored(topColor, top);
            ImGui.SetCursorPos(new Vector2(centre - ImGui.CalcTextSize(bottom).X / 2f, start.Y + KanjiTile + 4f + line));
            ImGui.TextColored(Theme.TextDim, bottom);
            x += width + 10f;
        }

        void Sign(string sign)
        {
            using (kanjiFont.PushIfReady())
            {
                var size = ImGui.CalcTextSize(sign);
                ImGui.SetCursorPos(new Vector2(x, start.Y + (KanjiTile - size.Y) / 2f));
                ImGui.TextColored(Theme.TextDim, sign);
                x += size.X + 18f;
            }
        }

        Piece("河", "river", "the kanji", Theme.Text);
        Sign("=");
        Piece("氵", "water", "the meaning", Theme.Text);
        Sign("+");
        Piece("可", "カ ka", "the sound", Theme.Accent);
        Sign("→");

        // The answer, level with the tiles.
        var y = start.Y + (KanjiTile - 2f * line) / 2f;
        ImGui.SetCursorPos(new Vector2(x, y));
        ImGui.TextColored(Theme.Accent, "Read カ (ka)");
        ImGui.SetCursorPos(new Vector2(x, y + line));
        ImGui.TextUnformatted("and it means river.");

        ImGui.SetCursorPos(new Vector2(start.X, start.Y + KanjiTile + 2f * line + 10f));
        Paragraph("So: the 氵 on the left says it's about water, and the 可 on the right gives away the reading.");
    }

    // Kanji sharing the sound piece 可, each as a tile with its pieces, reading and meaning.
    private void DrawKaFamily()
    {
        ImGui.Dummy(new Vector2(0f, 4f));
        foreach (var (kanji, pieces, meaning) in KaFamily)
        {
            var start = ImGui.GetCursorPos();
            Tile(kanji);
            var line = ImGui.GetTextLineHeightWithSpacing();
            var y = start.Y + (KanjiTile - 2f * line) / 2f;
            ImGui.SetCursorPos(new Vector2(start.X + KanjiTile + 14f, y));
            ImGui.TextColored(Theme.Accent, "カ ka");
            ImGui.SameLine(0f, 10f);
            ImGui.TextUnformatted(meaning);
            ImGui.SetCursorPos(new Vector2(start.X + KanjiTile + 14f, y + line));
            ImGui.TextColored(Theme.TextDim, pieces);
            ImGui.SetCursorPos(new Vector2(start.X, start.Y + KanjiTile + 8f));
        }
    }

    // Points with gold titles: "title: body".
    private static void Bullets((string Title, string Body)[] points)
    {
        ImGui.PushTextWrapPos(0f);
        foreach (var (title, body) in points)
        {
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 8f);
            ImGui.TextColored(Theme.Accent, "•");
            ImGui.SameLine(0f, 8f);
            ImGui.TextColored(Theme.Accent, title + ":");
            ImGui.SameLine(0f, 6f);
            ImGui.TextUnformatted(body);
        }
        ImGui.PopTextWrapPos();
    }

    // A smaller heading inside a section.
    private static void SubHeading(string text)
    {
        ImGui.Dummy(new Vector2(0f, 10f));
        ImGui.TextColored(Theme.Accent, text);
        ImGui.Dummy(new Vector2(0f, 2f));
    }

    // The four kinds, each with an example kanji as a tile, then its name, how it works and examples.
    private void DrawKinds()
    {
        foreach (var (tile, kind, term, how, example) in Kinds)
        {
            ImGui.Dummy(new Vector2(0f, 6f));
            var start = ImGui.GetCursorPos();
            Tile(tile);
            var x = start.X + KanjiTile + 16f;

            ImGui.SetCursorPos(new Vector2(x, start.Y));
            ImGui.BeginGroup();
            ImGui.TextColored(Theme.Accent, kind);
            ImGui.SameLine(0f, 10f);
            ImGui.TextColored(Theme.TextDim, term);
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(how);
            ImGui.TextColored(Theme.TextDim, example);
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();

            ImGui.SetCursorPos(new Vector2(start.X, Math.Max(start.Y + KanjiTile, ImGui.GetItemRectMax().Y - ImGui.GetWindowPos().Y + ImGui.GetScrollY()) + 4f));
            ImGui.Dummy(new Vector2(1f, 0f));
        }
    }

    // Tips with a gold number in front of the title, then the text under it. Plain text, no badges.
    private static void NumberedTips((string Title, string Body, string[] Points)[] tips)
    {
        for (var i = 0; i < tips.Length; i++)
        {
            var (title, body, points) = tips[i];
            ImGui.Dummy(new Vector2(0f, 6f));
            ImGui.TextColored(Theme.Accent, $"{i + 1}.  {title}");
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(body);
            foreach (var point in points)
            {
                ImGui.SetCursorPosX(ImGui.GetCursorPosX() + 16f);
                ImGui.TextColored(Theme.TextDim, point);
            }
            ImGui.PopTextWrapPos();
        }
    }

    // Short notes: the title in white, the explanation under it in grey.
    private static void Notes((string Title, string Body)[] notes)
    {
        ImGui.PushTextWrapPos(0f);
        foreach (var (title, body) in notes)
        {
            ImGui.Dummy(new Vector2(0f, 4f));
            ImGui.TextUnformatted(title);
            ImGui.TextColored(Theme.TextDim, body);
        }
        ImGui.PopTextWrapPos();
    }

    // The opening note: grey text, set apart only by its colour.
    private static void Intro(string text)
    {
        ImGui.PushTextWrapPos(0f);
        ImGui.TextColored(Theme.TextDim, text);
        ImGui.PopTextWrapPos();
    }

    // A tip to remember: a thin gold line on its left, no box. Gold text for the important ones.
    private static void Callout(string text, bool gold)
    {
        ImGui.Dummy(new Vector2(0f, 8f));
        var pos = ImGui.GetCursorScreenPos();
        var x = ImGui.GetCursorPosX();
        ImGui.SetCursorPosX(x + 16f);
        ImGui.PushTextWrapPos(0f);
        if (gold) ImGui.TextColored(Theme.Accent, text);
        else ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        var bottom = ImGui.GetItemRectMax().Y;
        ImGui.GetWindowDrawList().AddRectFilled(pos, new Vector2(pos.X + 3f, bottom), ImGui.GetColorU32(Theme.Accent), 1.5f);
        ImGui.Dummy(new Vector2(0f, 6f));
    }

    // A box with a gold bar on the left: a note, or (strong) a notice to remember.
    private static void Box(string text, bool strong = false) =>
        BoxAround(strong, () =>
        {
            if (strong) ImGui.TextColored(Theme.Accent, text);
            else ImGui.TextUnformatted(text);
        });

    // Draws the content first (on the front channel), then the box behind it at the height it
    // took, so the box always fits its text.
    private static void BoxAround(bool strong, Action content)
    {
        var draw = ImGui.GetWindowDrawList();
        var width = ImGui.GetContentRegionAvail().X;
        var pos = ImGui.GetCursorScreenPos();
        var pad = new Vector2(16f, 12f);
        var left = ImGui.GetCursorPosX() + pad.X + 6f;

        draw.ChannelsSplit(2);
        draw.ChannelsSetCurrent(1);
        ImGui.SetCursorScreenPos(pos + pad + new Vector2(6f, 0f));
        ImGui.BeginGroup();
        ImGui.PushTextWrapPos(left + width - 2f * pad.X - 6f);
        content();
        ImGui.PopTextWrapPos();
        ImGui.EndGroup();
        var height = ImGui.GetItemRectMax().Y - pos.Y + pad.Y;

        draw.ChannelsSetCurrent(0);
        draw.AddRectFilled(pos, pos + new Vector2(width, height), ImGui.GetColorU32(Theme.AccentDark with { W = strong ? 0.8f : 0.45f }), 8f);
        draw.AddRectFilled(pos + new Vector2(0f, 8f), pos + new Vector2(4f, height - 8f), ImGui.GetColorU32(Theme.Accent), 2f);
        if (strong) draw.AddRect(pos, pos + new Vector2(width, height), ImGui.GetColorU32(Theme.Accent), 8f, ImDrawFlags.None, 1.5f);
        draw.ChannelsMerge();

        ImGui.SetCursorScreenPos(pos + new Vector2(0f, height));
        ImGui.Dummy(new Vector2(width, 6f));
    }

    // Radicals give a clue to the meaning, with radicals and kanji that show it.
    private void DrawClues()
    {
        Heading("Radicals give clues");
        Paragraph("Most kanji are built from smaller parts, and one of them is the radical. The radical hints at " +
                  "what the kanji is about, its category: a kanji with 氵 (water) is often about water, one with " +
                  "言 (words) about speaking or writing.");
        Paragraph("A radical is a clue, not the whole meaning. The rest of the kanji narrows it down, and often " +
                  "tells you how the kanji is read.");
        ImGui.Dummy(new Vector2(0f, 4f));

        foreach (var (radical, meaning, kanji) in ClueExamples)
        {
            // The radical large and gold with its meaning, then its kanji as tiles with theirs under them.
            var start = ImGui.GetCursorPos();
            using (bigFont.PushIfReady())
                ImGui.TextColored(Theme.Accent, radical);
            ImGui.SetCursorPos(start + new Vector2(0f, 48f));
            ImGui.TextColored(Theme.TextDim, meaning);

            var x = start.X + 130f;
            foreach (var (k, m) in kanji)
            {
                ImGui.SetCursorPos(new Vector2(x, start.Y));
                Tile(k);
                var labelWidth = ImGui.CalcTextSize(m).X;
                ImGui.SetCursorPos(new Vector2(x + (KanjiTile - labelWidth) / 2f, start.Y + KanjiTile + 4f));
                ImGui.TextUnformatted(m);
                x += 100f;
            }

            ImGui.SetCursorPos(start + new Vector2(0f, KanjiTile + 32f));
            ImGui.Dummy(new Vector2(0f, 4f));
        }
    }

    // The seven places, each with its icon, its Japanese name and radicals that sit there.
    private void DrawPlaces()
    {
        Heading("Where radicals sit");
        Paragraph("A radical takes one of seven places in a kanji, and each place has a Japanese name. Many radicals " +
                  "change shape to fit their place: 水 (water) squeezes into 氵 on the left, 心 (heart) into 忄.");
        ImGui.Dummy(new Vector2(0f, 4f));

        var draw = ImGui.GetWindowDrawList();
        const float icon = 40f;
        foreach (var (position, name, where, radicals) in Places)
        {
            var start = ImGui.GetCursorPos();
            var screen = ImGui.GetCursorScreenPos();
            PositionIcon.Draw(draw, screen, icon, position);

            ImGui.SetCursorPos(start + new Vector2(icon + 16f, 0f));
            ImGui.TextColored(Theme.Accent, name);
            ImGui.SetCursorPos(start + new Vector2(icon + 16f, ImGui.GetTextLineHeightWithSpacing()));
            ImGui.TextColored(Theme.TextDim, where);

            ImGui.SetCursorPos(start + new Vector2(icon + 16f + 290f, (icon - 26f * 1.3f) / 2f));
            using (kanjiFont.PushIfReady())
                ImGui.TextUnformatted(radicals);

            ImGui.SetCursorPos(start + new Vector2(0f, icon + 12f));
        }
    }

    // Start with the radicals marked with a gold !.
    private void DrawWhereToStart()
    {
        Heading("Where to start");
        var start = ImGui.GetCursorPos();
        Tile("亻", important: true);
        ImGui.SetCursorPos(start + new Vector2(KanjiTile + 16f, 0f));
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted("In the Radicals list, learn the radicals marked with a gold ! first. They are the most " +
                              "common radicals, so each one you learn helps you with many kanji at once, and your " +
                              "kanji knowledge grows faster. The Important button on the left shows just them.");
        ImGui.PopTextWrapPos();
        ImGui.SetCursorPosY(Math.Max(ImGui.GetCursorPosY(), start.Y + KanjiTile + 6f));
    }

    // Next: the guideline for kanji.
    private void DrawNext()
    {
        Heading("Next");
        Paragraph("Once you have a broad idea of what radicals are and how kanji use them, read the Study Guideline " +
                  "for kanji too. It shows how to put this together to read a kanji you have never seen.");
        if (Theme.Button("Open the kanji guideline")) plugin.ToggleStudyGuide(StudySubject.Kanji);
        ImGui.Dummy(new Vector2(0f, 8f));
    }

    // A kanji in a square tile; an important radical has a gold ! in its corner, as in the Radicals list.
    private void Tile(string text, bool important = false)
    {
        var pos = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(KanjiTile));
        var draw = ImGui.GetWindowDrawList();
        var rounding = KanjiTile * 0.18f;
        draw.AddRectFilled(pos, pos + new Vector2(KanjiTile), ImGui.GetColorU32(Theme.Frame), rounding);
        draw.AddRect(pos, pos + new Vector2(KanjiTile), ImGui.GetColorU32(Theme.CardBorder), rounding, ImDrawFlags.None, 1f);
        using (kanjiFont.PushIfReady())
        {
            var size = ImGui.CalcTextSize(text);
            draw.AddText(pos + (new Vector2(KanjiTile) - size) / 2f, ImGui.GetColorU32(Theme.Text), text);
        }

        if (important)
        {
            var size = ImGui.CalcTextSize("!");
            draw.AddText(pos + new Vector2(KanjiTile - size.X - 5f, 1f), ImGui.GetColorU32(Theme.Accent), "!");
        }
    }

    private static void Heading(string text)
    {
        ImGui.Dummy(new Vector2(0f, 12f));
        using (Theme.HeaderFont?.Push())
            ImGui.TextColored(Theme.Accent, text);
        ImGui.Separator();
        ImGui.Dummy(new Vector2(0f, 4f));
    }

    private static void Paragraph(string text)
    {
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.Dummy(new Vector2(0f, 2f));
    }
}
