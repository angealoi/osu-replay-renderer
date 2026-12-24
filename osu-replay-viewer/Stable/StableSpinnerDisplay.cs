using osu.Framework.Graphics;
using osu.Framework.Utils;
using osu.Game.Graphics.Sprites;
using osu.Game.Rulesets.Osu.Objects.Drawables;
using osu.Game.Rulesets.UI;
using osu.Game.Skinning;
using osuTK;
using osuTK.Graphics;
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace osu_replay_renderer_netcore.Stable
{
    /// <summary>
    /// Makes the bonus a spinner shows the one osu!stable gives: a thousand more each time,
    /// when stable would give it, and never a "MAX". The skin's own number is used, told
    /// what to say and when to show, so it looks as the skin has it.
    /// </summary>
    public static class StableSpinnerDisplay
    {
        /// <summary>The bonus number of each spinner body seen so far. Null where the skin has none.</summary>
        private static readonly ConditionalWeakTable<Drawable, Found> numbers = new ConditionalWeakTable<Drawable, Found>();

        private sealed class Found
        {
            public OsuSpriteText Text;
        }

        /// <summary>Call once every frame, after the spinners have updated themselves.</summary>
        /// <param name="time">Where the song is.</param>
        public static void Apply(Playfield playfield, StableSpinners spinners, double time)
        {
            foreach (var drawable in playfield.HitObjectContainer.AliveObjects.OfType<DrawableSpinner>())
            {
                if (drawable.Body?.Drawable is not Drawable body)
                    continue;

                var text = numbers.GetValue(body, find).Text;

                if (text == null || !spinners.Bonuses.TryGetValue(drawable.HitObject, out var times))
                    continue;

                int given = 0;
                while (given < times.Count && times[given] <= time)
                    given++;

                if (given == 0)
                {
                    text.Alpha = 0;
                    continue;
                }

                double since = time - times[given - 1];

                text.Text = (given * 1000).ToString(NumberFormatInfo.InvariantInfo);
                text.Colour = Color4.White;

                // Each skin's own way of showing a new number, set by hand: its own would go by lazer's count.
                if (text is LegacySpriteText)
                {
                    const float sprite_scale = 0.625f;

                    text.Alpha = Interpolation.ValueAt(since, 1f, 0f, 0, 800, Easing.Out);
                    text.Scale = new Vector2(Interpolation.ValueAt(since, sprite_scale * 2f, sprite_scale * 1.28f, 0, 800, Easing.Out));
                }
                else
                {
                    text.Alpha = Interpolation.ValueAt(since, 1f, 0f, 0, 1500);
                    text.Scale = new Vector2(Interpolation.ValueAt(since, 1.5f, 1f, 0, 1000, Easing.OutQuint));
                }
            }
        }

        /// <summary>Every skin's spinner keeps its bonus number under this name.</summary>
        private static Found find(Drawable body)
        {
            for (Type type = body.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField("bonusCounter", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

                if (field != null)
                    return new Found { Text = field.GetValue(body) as OsuSpriteText };
            }

            return new Found();
        }
    }
}
