using osu.Game.Beatmaps;
using osu.Game.Online.API.Requests.Responses;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.Online
{
    /// <summary>
    /// What was learned from the osu! website about the play being rendered. Gathered once
    /// before rendering starts; the video's screens only read it.
    /// </summary>
    public static class OnlineContext
    {
        /// <summary>The player as the website knows them, with their avatar. Null when unknown.</summary>
        public static APIUser Player;

        /// <summary>The beatmap's global leaderboard, best first. Null when it was not fetched.</summary>
        public static List<SoloScoreInfo> Leaderboard;

        /// <summary>Whether the beatmap is ranked, loved and so on. Null when unknown.</summary>
        public static BeatmapOnlineStatus? Status;
    }
}
