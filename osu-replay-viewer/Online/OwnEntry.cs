using osu.Game.Online.API.Requests.Responses;
using osu.Game.Scoring;
using System;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.Online
{
    /// <summary>
    /// Finds the play being rendered among a beatmap's scores on the website.
    /// </summary>
    public static class OwnEntry
    {
        /// <param name="scores">The beatmap's scores.</param>
        /// <param name="score">The play.</param>
        /// <param name="player">Who made it, when that is known.</param>
        /// <returns>Where in the list the play is, or -1 when it is not on it.</returns>
        public static int Find(List<SoloScoreInfo> scores, ScoreInfo score, APIUser player)
        {
            // An account that was only chosen for the play did not make it.
            if (OnlineContext.PlayerAssigned)
                player = null;

            int own = scores.FindIndex(s => score.OnlineID > 0 && s.ID == (ulong)score.OnlineID);

            // One made in osu!stable goes by the number it was given there.
            if (own < 0 && score.LegacyOnlineID > 0)
                own = scores.FindIndex(s => s.LegacyScoreId == (ulong)score.LegacyOnlineID);
            if (own < 0 && player != null)
                own = scores.FindIndex(s => s.UserID == player.OnlineID && s.TotalScore == Stable.StablePlay.ScoreOf(score));

            // Its replay has no number when it was saved before the score was sent, and its score
            // is worked out differently there and here. When it was made and its combo tell it.
            if (own < 0 && player != null && score.OnlineID <= 0 && score.LegacyOnlineID <= 0)
            {
                own = scores.FindIndex(s => s.LegacyScoreId != null && s.UserID == player.OnlineID && s.MaxCombo == score.MaxCombo
                                            && Math.Abs((s.EndedAt - score.Date).TotalSeconds) < 60);
            }

            return own;
        }
    }
}
