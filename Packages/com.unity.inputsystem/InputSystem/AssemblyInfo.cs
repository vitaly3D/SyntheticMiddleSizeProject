using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

// Keep in sync with "Packages/com.unity.inputsystem/package.json". System.Version has no prerelease suffix.
[assembly: AssemblyVersion("7.1.0")]
[assembly: InternalsVisibleTo("Unity.InputSystem.TestFramework")]
[assembly: InternalsVisibleTo("Unity.InputSystem.Tests.Editor")]
[assembly: InternalsVisibleTo("Unity.InputSystem.Tests")]
[assembly: InternalsVisibleTo("Unity.InputSystem.PerformanceTests")]
[assembly: InternalsVisibleTo("Unity.InputSystem.PerformanceTests.Common")]
[assembly: InternalsVisibleTo("Unity.InputSystem.PerformanceTests.PlayMode")]
[assembly: InternalsVisibleTo("Unity.InputSystem.PerformanceTests.VirtualDevices")]
[assembly: InternalsVisibleTo("Unity.InputSystem.IntegrationTests")]
[assembly: InternalsVisibleTo("Unity.InputSystem.ForUI.Editor")]
[assembly: InternalsVisibleTo("Unity.InputSystem.ForUI")] // To avoid minor bump
[assembly: InternalsVisibleTo("Unity.AI.Assistant.Editor")]
[assembly: InternalsVisibleTo("Unity.InputSystem.EditorDevelopmentTools")]

namespace UnityEngine.InputSystem
{
    internal static class InputSystemPackage
    {
        public static readonly Version version = ReadVersion();
        public static readonly string docUrl = $"https://docs.unity3d.com/Packages/com.unity.inputsystem@{version.Major}.{version.Minor}";

        static Version ReadVersion()
        {
            var assemblyVersion = typeof(InputSystemPackage).Assembly.GetName().Version;
            return new Version(assemblyVersion.Major, assemblyVersion.Minor, assemblyVersion.Build);
        }
    }

    // Takes a page relative to the package documentation root, e.g. "manual/action-assets.html".
    [Conditional("UNITY_EDITOR")]
    internal sealed class InputSystemHelpURLAttribute : HelpURLAttribute
    {
        public InputSystemHelpURLAttribute(string page)
            : base($"{InputSystemPackage.docUrl}/{page}")
        {
        }
    }
}
