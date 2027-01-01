// Open source under the GNU GPL, version 3, with extra permissions: see LICENSE and LICENSE-EXTRA.md
namespace Rhythm
{
    /// <summary>Timeline's clock; only touched when Timeline is installed.</summary>
    internal static class RhythmClock
    {
        public static bool Playing => BakeShared.TimelineRows.Installed && IsPlaying();
        public static float Now => BakeShared.TimelineRows.Installed ? Time() : 0f;
        public static float Duration => BakeShared.TimelineRows.Installed ? Length() : 0f;

        // In methods of their own, so nothing here needs Timeline's DLL before it is asked for.
        private static bool IsPlaying() => Timeline.Timeline.isPlaying;
        private static float Time() => Timeline.Timeline.playbackTime;
        private static float Length() => Timeline.Timeline.duration;
    }
}
