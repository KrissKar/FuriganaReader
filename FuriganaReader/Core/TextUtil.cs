using System.Text;
using System.Text.RegularExpressions;

namespace FuriganaReader.Core;

internal static class TextUtil
{
    // The game writes a line break inside a string as the marker 0x02 0x10 0x01 0x03.
    // Turn those into real new lines before the other markers are removed.
    private static readonly Regex NewLinePayload =
        new("\u0002\u0010[^\u0003]{0,2}\u0003", RegexOptions.Compiled);

    // Game strings can contain other macro payloads wrapped in 0x02 ... 0x03. Strip them.
    private static readonly Regex MacroPayload =
        new("\u0002.*?\u0003", RegexOptions.Compiled | RegexOptions.Singleline);

    public static string Clean(string raw)
    {
        var s = NewLinePayload.Replace(raw, "\n");
        s = MacroPayload.Replace(s, string.Empty);
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');

        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c == '\n')
            {
                sb.Append(c);
                continue;
            }

            if (char.IsControl(c)) continue;

            // Private use area: the game's special icon glyphs (gil, arrows, etc).
            if (c >= '' && c <= '') continue;

            sb.Append(c);
        }

        return sb.ToString().Trim();
    }

    public static bool IsKanji(char c) =>
        (c >= '一' && c <= '鿿') ||
        (c >= '㐀' && c <= '䶿') ||
        c == '々' || // repeat mark
        c == '〆';

    public static bool HasKanji(string s)
    {
        foreach (var c in s)
            if (IsKanji(c))
                return true;
        return false;
    }

    public static bool IsKana(char c) =>
        (c >= 'ぁ' && c <= 'ゖ') || // hiragana
        (c >= 'ァ' && c <= 'ヺ') || // katakana
        c == 'ー';                      // long vowel mark

    public static char ToHiragana(char c) =>
        c >= 'ァ' && c <= 'ヶ' ? (char)(c - 0x60) : c;

    public static string ToKatakana(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(c >= 'ぁ' && c <= 'ゖ' ? (char)(c + 0x60) : c);
        return sb.ToString();
    }

    public static string ToHiragana(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(ToHiragana(c));
        return sb.ToString();
    }
}
