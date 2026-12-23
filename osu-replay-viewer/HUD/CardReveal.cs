using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Platform;
using System;
using System.Collections.Generic;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// How the contents of an <see cref="InfoCard"/> come in, one after another, once the card
    /// itself does. Everything is hidden as it is added here and shown by <see cref="Play"/>.
    /// All times are in milliseconds from then on.
    ///
    /// Hidden things keep their place, and move sideways only: the card is as tall as what is in
    /// it, and would change its height with them otherwise.
    /// </summary>
    class CardReveal
    {
        private const double fade_duration = 350;
        private const float slide_distance = 16;

        private readonly List<Action<double>> steps = new List<Action<double>>();
        private readonly GameHost host;

        public CardReveal(GameHost host)
        {
            this.host = host;
        }

        /// <summary>Fade something in. What is not meant to be seen at all stays that way.</summary>
        public T Fade<T>(T drawable, double at) where T : Drawable
        {
            float alpha = drawable.Alpha;
            if (alpha <= 0) return drawable;

            drawable.Alpha = 0;
            drawable.AlwaysPresent = true;

            steps.Add(speed => after(drawable, at * speed, () => drawable.FadeTo(alpha, fade_duration * speed, Easing.OutQuad)));
            return drawable;
        }

        /// <summary>
        /// Fade something in while it moves into place from the left, or from the right. Not for
        /// what a flow container places, which moves it back.
        /// </summary>
        public T Slide<T>(T drawable, double at, bool fromRight = false) where T : Drawable
        {
            Fade(drawable, at);

            steps.Add(speed =>
            {
                float place = drawable.X;
                drawable.X = place + (fromRight ? slide_distance : -slide_distance);
                after(drawable, at * speed, () => drawable.MoveToX(place, fade_duration * 1.4 * speed, Easing.OutQuint));
            });
            return drawable;
        }

        /// <summary>
        /// Fill a bar from its left end. It is widened, not moved in from the left: only the
        /// innermost of the round shapes that cut each other off is drawn round, and the bar's
        /// own end would come out square meanwhile.
        /// </summary>
        /// <param name="fill">The filled part.</param>
        /// <param name="from">The width it begins with, in the unit of its width: enough for its two round ends.</param>
        public T Fill<T>(T fill, float from, double at, double duration) where T : Drawable
        {
            float full = fill.Width;
            fill.Width = Math.Min(from, full);

            steps.Add(speed => after(fill, at * speed, () => fill.ResizeWidthTo(full, duration * speed, Easing.OutQuint)));
            return fill;
        }

        /// <summary>Count a number up from nothing. It ends on exactly what <paramref name="format"/> makes of the value.</summary>
        public T Count<T>(T text, double value, Func<double, string> format, double at, double duration, Easing easing = Easing.OutQuint) where T : SpriteText
        {
            text.Text = format(0);
            steps.Add(speed => StartCount(text, value, format, at * speed, duration * speed, easing));
            return text;
        }

        /// <summary>The same for a number whose time is not known until the card is shown: it is counted from now on.</summary>
        public void StartCount(SpriteText text, double value, Func<double, string> format, double at, double duration, Easing easing)
        {
            var number = new RollingNumber(text, host, format);
            after(text, at, () => number.RollTo(value, duration, easing));
        }

        /// <summary>Show everything.</summary>
        /// <param name="speed">What every time is multiplied by: less than 1 for a card that is not up for long.</param>
        public void Play(double speed)
        {
            foreach (var step in steps) step(speed);
        }

        private static void after(Drawable drawable, double delay, Action start)
        {
            using (drawable.BeginDelayedSequence(delay))
                start();
        }
    }
}
