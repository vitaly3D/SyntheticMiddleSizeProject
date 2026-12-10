using System.Collections.Generic;

namespace Unity.GraphAuthoring.Editor.ProviderSystem.Reflection.Hints
{
    internal static class HintUtils
    {
        internal static T GetHint<T>(this IReadOnlyCollection<IStrongHint> hints) where T : class, IStrongHint
        {
            if (hints == null) return null;
            foreach (var h in hints)
                if (h.GetType() == typeof(T)) return (T)h;
            return null;
        }
    }
}
