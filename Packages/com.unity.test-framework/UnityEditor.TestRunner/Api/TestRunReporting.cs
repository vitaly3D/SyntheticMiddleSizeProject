using System;
using UnityEngine.TestTools;

namespace UnityEditor.TestTools.TestRunner.Api
{
    // The one reporter of a test run; each test must be reported once.
    internal static class TestRunReporting
    {
        internal static ITestRunReporter Reporter { get; set; }

        // Replaces the current reporter, such as the test framework's own Unity Test Protocol one.
        public static void Use(ITestRunReporter reporter)
        {
            if (reporter == null)
                throw new ArgumentNullException(nameof(reporter));

            if (Reporter != null)
                TestRunnerApi.UnregisterTestCallback(Reporter);
            Reporter = reporter;
            TestRunnerApi.RegisterTestCallback(reporter);
            CustomSpan.Listener = reporter;
        }

        internal static ITestSourceLocator SourceLocator { get; set; }

        // A test method's source file and line, as the test framework reports them; false for a suite.
        public static bool TryGetSourceLocation(ITestAdaptor test, out string filePath, out int lineNumber)
        {
            if (test == null)
                throw new ArgumentNullException(nameof(test));

            if (test.IsSuite || test.Method == null || test.TypeInfo == null)
            {
                filePath = null;
                lineNumber = 0;
                return false;
            }

            var location = (SourceLocator ?? TestSourceLocator.Instance).GetSourceLocation(test.TypeInfo.Type, test.Method.MethodInfo);
            filePath = location.FilePath;
            lineNumber = location.LineNumber;
            return true;
        }
    }
}
