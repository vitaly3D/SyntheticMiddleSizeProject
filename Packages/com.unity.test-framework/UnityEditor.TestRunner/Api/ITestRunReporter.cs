using UnityEngine.TestTools;

namespace UnityEditor.TestTools.TestRunner.Api
{
    // A test run's tests, suites and the custom spans inside them, as one unit.
    internal interface ITestRunReporter : ICallbacks, ITestRunSpanListener
    {
        // The reporter's own output in the log, kept out of the tests' output.
        bool IsOwnLogMessage(string message);
    }
}
