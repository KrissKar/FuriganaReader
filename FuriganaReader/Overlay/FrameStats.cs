using System.Diagnostics;

namespace FuriganaReader.Overlay;

/// <summary>
/// Measures how much time each part of the plugin takes per frame, averaged over one second.
/// Shown in the Debug Menu. Everything here runs on the game's main thread.
/// </summary>
public static class FrameStats
{
    public enum Part
    {
        Tooltips,  // Furigana Tooltips layout
        Overlay,   // walking windows and placing furigana
        Hover,     // finding the text under the mouse
        Capture,   // the Debug Menu's captured text list
        Draw,      // drawing the furigana with ImGui
    }

    public const int PartCount = 5;

    private static readonly long[] ticks = new long[PartCount];
    private static long textNodes;
    private static long readings;
    private static int frames;
    private static long windowStart = Stopwatch.GetTimestamp();

    /// <summary>Average milliseconds per frame of each part over the last second.</summary>
    public static readonly double[] Ms = new double[PartCount];

    /// <summary>Average text nodes looked at and readings drawn per frame over the last second.</summary>
    public static double TextNodes { get; private set; }
    public static double Readings { get; private set; }

    public static long Start() => Stopwatch.GetTimestamp();

    public static void Stop(Part part, long start) => ticks[(int)part] += Stopwatch.GetTimestamp() - start;

    public static void CountTextNode() => textNodes++;

    public static void CountReadings(int count) => readings += count;

    /// <summary>Called once per frame. Publishes the averages once a second.</summary>
    public static void EndFrame()
    {
        frames++;

        var now = Stopwatch.GetTimestamp();
        if (now - windowStart < Stopwatch.Frequency) return;

        var msPerTick = 1000.0 / Stopwatch.Frequency;
        for (var i = 0; i < PartCount; i++)
        {
            Ms[i] = ticks[i] * msPerTick / frames;
            ticks[i] = 0;
        }

        TextNodes = (double)textNodes / frames;
        Readings = (double)readings / frames;
        textNodes = 0;
        readings = 0;
        frames = 0;
        windowStart = now;
    }
}
