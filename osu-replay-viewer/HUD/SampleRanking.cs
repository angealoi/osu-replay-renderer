using osu.Game.Online.API;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using System.Collections.Generic;
using System.Linq;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// A made-up ranking for the layout editor, so the leaderboard can be placed without
    /// asking the osu! servers for a real one.
    /// </summary>
    public static class SampleRanking
    {
        public static List<SoloScoreInfo> Create(int rulesetId)
        {
            var ranks = new[] { ScoreRank.XH, ScoreRank.X, ScoreRank.SH, ScoreRank.S, ScoreRank.A, ScoreRank.A, ScoreRank.B, ScoreRank.B, ScoreRank.C, ScoreRank.D, ScoreRank.A, ScoreRank.S };
            string[][] mods = { new[] { "HD", "DT" }, new[] { "HR" }, new[] { "HD" }, new string[0], new[] { "DT" }, new[] { "EZ" }, new string[0], new[] { "HD", "HR", "DT" }, new[] { "HD", "HR" }, new[] { "HD" }, new string[0], new[] { "HD" } };

            var ranking = new List<SoloScoreInfo>();

            for (int i = 0; i < ranks.Length; i++)
            {
                ranking.Add(new SoloScoreInfo
                {
                    TotalScore = 1_000_000 - i * 85_000,
                    Accuracy = 1 - i * 0.012,
                    MaxCombo = 840 - i * 50,
                    Rank = ranks[i],
                    PP = 150 - i * 11,
                    RulesetID = rulesetId,
                    Mods = mods[i].Select(m => new APIMod { Acronym = m }).ToArray(),
                    // No online id: the guest picture is shown and nothing is fetched.
                    User = new APIUser { Username = $"Player {i + 1}", Id = 1 },
                    Statistics = new Dictionary<HitResult, int> { [HitResult.Great] = 600, [HitResult.Miss] = i / 2 },
                });
            }

            return ranking;
        }
    }
}
