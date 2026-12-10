using System;

namespace UnityEngine.TestRunner.NUnitExtensions.Runner
{
    internal static class TestRunWorld
    {
        internal static void Create()
        {
            EntitiesWorldHooks.CreateTestWorld(!Application.isPlaying).Free();
        }

        internal static void Pop()
        {
            EntitiesWorldHooks.PopCurrentlyActiveWorld(default);
        }

        internal static void Dispose()
        {
            EntitiesWorldHooks.DisposeWorld(default);
        }
    }
}
