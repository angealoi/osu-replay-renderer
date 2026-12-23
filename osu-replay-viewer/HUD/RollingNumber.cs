using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Sprites;
using osu.Framework.Graphics.Transforms;
using osu.Framework.Platform;
using osu_replay_renderer_netcore.CustomHosts;
using System;

namespace osu_replay_renderer_netcore.HUD
{
    /// <summary>
    /// A number that runs to each new value instead of jumping there. It begins at nothing and
    /// ends on exactly what its format makes of the value.
    /// </summary>
    class RollingNumber
    {
        private readonly SpriteText text;
        private readonly BindableDouble number = new BindableDouble();

        private double target;
        private long changedIn = -1;

        public RollingNumber(SpriteText text, GameHost host, Func<double, string> format)
        {
            this.text = text;
            text.Text = format(0);

            number.BindValueChanged(n =>
            {
                // Once in a frame of the video. Motion blur would lay all the digits passed
                // within one over each other, and none could be read.
                long frame = ((ReplayRecordGameHost)host).OutputFrame;
                if (frame == changedIn && n.NewValue != target) return;

                changedIn = frame;
                text.Text = format(n.NewValue);
            });
        }

        /// <summary>Run to a value from wherever the number is by now.</summary>
        public void RollTo(double value, double duration, Easing easing = Easing.OutQuad)
        {
            target = value;
            text.TransformBindableTo(number, value, duration, easing);
        }
    }
}
