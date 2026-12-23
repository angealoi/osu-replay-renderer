using System;
using System.Collections.Generic;
using System.Linq;

namespace OsuReplayRendererGui
{
    /// <summary>
    /// What the renderer's --list-json command writes.
    /// </summary>
    public class LibraryListing
    {
        public string DataFolder { get; set; } = "";
        public List<ScoreRow> Scores { get; set; } = new();
        public List<SkinChoice> Skins { get; set; } = new();
    }

    public class ScoreRow
    {
        public Guid Id { get; set; }
        public string Title { get; set; } = "";
        public string Artist { get; set; } = "";
        public string Difficulty { get; set; } = "";
        public string Mapper { get; set; } = "";
        public string Player { get; set; } = "";
        public string Ruleset { get; set; } = "";
        public string[] Mods { get; set; } = Array.Empty<string>();
        public long TotalScore { get; set; }
        public double Accuracy { get; set; }
        public int MaxCombo { get; set; }
        public double? PP { get; set; }
        public string Rank { get; set; } = "";
        public double StarRating { get; set; }
        public double LengthSeconds { get; set; }
        public DateTimeOffset Date { get; set; }

        // Display forms used by the table.
        public string DateText => Date.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        public string Song => $"{Artist} - {Title} [{Difficulty}]";
        public string ModsText => Mods.Length == 0 ? "-" : string.Join(" ", Mods);
        public string AccuracyText => $"{Math.Floor(Accuracy * 10000) / 100:F2}%";
        public string ScoreText => TotalScore.ToString("N0");
        public string ComboText => $"{MaxCombo}x";
        public string StarText => StarRating > 0 ? $"{StarRating:F2}" : "-";
        public string LengthText => TimeSpan.FromSeconds(LengthSeconds).ToString(LengthSeconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

        public string RulesetText => Ruleset switch
        {
            "osu" => "osu!",
            "taiko" => "taiko",
            "fruits" => "catch",
            "mania" => "mania",
            _ => Ruleset
        };

        public bool Matches(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;

            // Every word typed has to appear somewhere in the row.
            string haystack = $"{Song} {Player} {Mapper} {ModsText} {RulesetText}";
            return query.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                        .All(word => haystack.Contains(word, StringComparison.OrdinalIgnoreCase));
        }
    }

    public class SkinChoice
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";

        public override string ToString() => Name;
    }

    /// <summary>
    /// An entry in one of the settings drop-downs: text for the user, a value for the renderer.
    /// </summary>
    public record Choice<T>(string Label, T Value)
    {
        public override string ToString() => Label;
    }
}
