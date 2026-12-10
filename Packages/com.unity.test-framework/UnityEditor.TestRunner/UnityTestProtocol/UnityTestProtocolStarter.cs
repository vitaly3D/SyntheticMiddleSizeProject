using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine.TestRunner.TestProtocol;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    [InitializeOnLoad]
    internal static class UnityTestProtocolStarter
    {
        static UnityTestProtocolStarter()
        {
            //Ensuring that it is used only when tests are run using UTR.
            // A reporter installed by another package first takes the run instead.
            if (IsEnabled() && TestRunReporting.Reporter == null)
            {
                SpanContext.Install(SpanIdStateHolder.instance.State, new UtpSpanSink(new UtpDebugLogger()));
                TestRunReporting.Use(new UnityTestProtocolListener(GetRepositoryPath(Environment.GetCommandLineArgs())));
            }
        }

        // Command line can't change mid-process, so cache it.
        private static readonly Lazy<bool> s_IsEnabled = new Lazy<bool>(() =>
        {
            var commandLineArgs = Environment.GetCommandLineArgs();
            return commandLineArgs.Contains("-automated") && commandLineArgs.Contains("-runTests");
        });

        internal static bool IsEnabled() => s_IsEnabled.Value;

        private static string GetRepositoryPath(IReadOnlyList<string> commandLineArgs)
        {
            for (var i = 0; i < commandLineArgs.Count; i++)
            {
                if (commandLineArgs[i].Equals("-projectRepositoryPath"))
                {
                    return commandLineArgs[i + 1];
                }
            }
            return string.Empty;
        }
    }
}
