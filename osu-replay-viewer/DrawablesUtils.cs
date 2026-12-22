using osu.Framework.Extensions.IEnumerableExtensions;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using System;
using System.Collections.Generic;
using System.Reflection;

namespace osu_replay_renderer_netcore
{
    static class DrawablesUtils
    {
        private const BindingFlags instance_flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;

        public static void RemoveRecursive(this Container<Drawable> container, Predicate<Drawable> predicate)
        {
            container.RemoveAll(predicate, true);
            container.ForEach(drawable =>
            {
                if (drawable is Container<Drawable> container2) RemoveRecursive(container2, predicate);
                else if (drawable is FillFlowContainer fillFlow) RemoveRecursive(fillFlow, predicate);
            });
        }

        public static Drawable GetInternalChild(CompositeDrawable drawable)
        {
            PropertyInfo property = typeof(CompositeDrawable).GetProperty("InternalChild", instance_flags);
            return property.GetValue(drawable) as Drawable;
        }

        public static IReadOnlyList<Drawable> GetInternalChildren(CompositeDrawable drawable)
        {
            PropertyInfo property = typeof(CompositeDrawable).GetProperty("InternalChildren", instance_flags);
            return property.GetValue(drawable) as IReadOnlyList<Drawable>;
        }
    }
}
