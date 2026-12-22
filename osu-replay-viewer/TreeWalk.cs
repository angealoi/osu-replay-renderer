using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace osu_replay_renderer_netcore
{
    /// <summary>
    /// Goes through everything below a drawable. The framework's own ChildrenOfType does the
    /// same through a chain of enumerators, one for every level, which is many times slower;
    /// that matters for what has to be looked for on every frame.
    /// </summary>
    public static class TreeWalk
    {
        private static readonly Func<CompositeDrawable, IReadOnlyList<Drawable>> children =
            (Func<CompositeDrawable, IReadOnlyList<Drawable>>)typeof(CompositeDrawable)
                .GetProperty("InternalChildren", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance)
                .GetMethod.CreateDelegate(typeof(Func<CompositeDrawable, IReadOnlyList<Drawable>>));

        /// <summary>Hand every drawable below <paramref name="root"/>, and itself, to <paramref name="found"/>.</summary>
        public static void Visit<T>(Drawable root, List<T> found) where T : class
        {
            if (root is T match) found.Add(match);

            if (root is not CompositeDrawable composite) return;

            IReadOnlyList<Drawable> below = children(composite);

            for (int i = 0; i < below.Count; i++)
                Visit(below[i], found);
        }
    }
}
