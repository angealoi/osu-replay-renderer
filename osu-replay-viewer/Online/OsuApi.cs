using Newtonsoft.Json;
using osu.Game.Online.API.Requests.Responses;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;

namespace osu_replay_renderer_netcore.Online
{
    /// <summary>
    /// Read-only access to the osu! website's API, signed in as an OAuth application
    /// (the "client credentials" grant): no user logs in and no password is involved.
    /// That reaches everything public: global leaderboards, users, beatmap details.
    /// </summary>
    public sealed class OsuApi : IDisposable
    {
        private const string endpoint = "https://osu.ppy.sh/api/v2/";
        private const string token_endpoint = "https://osu.ppy.sh/oauth/token";

        /// <summary>Name of the environment variable the client id is passed in.</summary>
        public const string CLIENT_ID_VARIABLE = "OSU_REPLAY_RENDERER_CLIENT_ID";

        /// <summary>Name of the environment variable the client secret is passed in.</summary>
        public const string CLIENT_SECRET_VARIABLE = "OSU_REPLAY_RENDERER_CLIENT_SECRET";

        private readonly HttpClient http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        private readonly string clientId;
        private readonly string clientSecret;
        private bool authorised;

        /// <summary>What the website answered to each question so far; null where it has no such thing.</summary>
        public Dictionary<string, string> Answers { get; } = new Dictionary<string, string>();

        /// <summary>Whether <see cref="Answers"/> were given beforehand, and the website is not asked.</summary>
        private readonly bool answered;

        /// <summary>One that repeats what the website told another program, and fails where that one got no answer.</summary>
        public OsuApi(Dictionary<string, string> answers)
        {
            Answers = answers;
            answered = true;
        }

        public OsuApi(string clientId, string clientSecret)
        {
            this.clientId = clientId;
            this.clientSecret = clientSecret;

            http.DefaultRequestHeaders.UserAgent.ParseAdd("osu-replay-renderer");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/json");

            // Asks for scores in the form osu!lazer itself reads, with lazer's scoring.
            Version game = typeof(SoloScoreInfo).Assembly.GetName().Version ?? new Version(2025, 101);
            http.DefaultRequestHeaders.Add("x-api-version", (game.Major * 10000 + game.Minor).ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>The credentials given through the environment, or null when there are none.</summary>
        public static OsuApi FromEnvironment()
        {
            string id = Environment.GetEnvironmentVariable(CLIENT_ID_VARIABLE)?.Trim();
            string secret = Environment.GetEnvironmentVariable(CLIENT_SECRET_VARIABLE)?.Trim();

            return string.IsNullOrEmpty(id) || string.IsNullOrEmpty(secret) ? null : new OsuApi(id, secret);
        }

        private void authorise()
        {
            if (authorised) return;

            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["grant_type"] = "client_credentials",
                ["scope"] = "public"
            });

            using HttpResponseMessage response = http.PostAsync(token_endpoint, form).GetAwaiter().GetResult();
            string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"osu! refused the client id and secret ({(int)response.StatusCode}).");

            var token = JsonConvert.DeserializeObject<TokenResponse>(body);
            if (string.IsNullOrEmpty(token?.AccessToken))
                throw new InvalidOperationException("osu! gave no access token.");

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            authorised = true;
        }

        private T get<T>(string target) where T : class
        {
            if (answered)
            {
                if (!Answers.TryGetValue(target, out string known)) throw new InvalidOperationException("osu! gave no answer.");
                return known == null ? null : JsonConvert.DeserializeObject<T>(known);
            }

            authorise();

            using HttpResponseMessage response = http.GetAsync(endpoint + target).GetAwaiter().GetResult();

            // Not on the website: an unsubmitted beatmap, a name nobody has.
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Answers[target] = null;
                return null;
            }

            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"osu! answered {(int)response.StatusCode} to {target.Split('?')[0]}.");

            string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            Answers[target] = body;
            return JsonConvert.DeserializeObject<T>(body);
        }

        /// <summary>The best scores set on a beatmap worldwide, best first. Empty when it has no leaderboard.</summary>
        /// <param name="stableOnly">Only those made in osu!stable, in the order of the scores they had there.</param>
        public List<SoloScoreInfo> GetScores(int beatmapId, string rulesetShortName, bool stableOnly = false, int limit = 50)
            => get<APIScoresCollection>($"beatmaps/{beatmapId}/scores?type=global&mode={Uri.EscapeDataString(rulesetShortName)}&limit={limit}{(stableOnly ? "&legacy_only=1" : "")}")?.Scores
               ?? new List<SoloScoreInfo>();

        /// <summary>A user by number, or null when there is none of it.</summary>
        public APIUser GetUser(int id, string rulesetShortName)
            => get<APIUser>($"users/{id}/{Uri.EscapeDataString(rulesetShortName)}?key=id");

        /// <summary>A user by name, or null when nobody has it.</summary>
        public APIUser LookupUser(string username, string rulesetShortName)
            => get<APIUser>($"users/@{Uri.EscapeDataString(username)}/{Uri.EscapeDataString(rulesetShortName)}");

        /// <summary>A beatmap by the hash of its file, or null when the website does not have it.</summary>
        public APIBeatmap LookupBeatmap(string md5)
            => get<APIBeatmap>($"beatmaps/lookup?checksum={Uri.EscapeDataString(md5)}");

        public void Dispose() => http.Dispose();

        private class TokenResponse
        {
            [JsonProperty("access_token")]
            public string AccessToken;
        }
    }
}
