using System;

namespace UnityEngine.TestTools
{
    // Receives the named timed regions a test run reports through CustomSpan. Main thread only.
    internal interface ITestRunSpanListener
    {
        // Returns the id End is called with; its format is the listener's own.
        string Begin(string name);

        void End(string id);

        // Both times are UTC, and endUtc is not before startUtc.
        void Record(string name, DateTime startUtc, DateTime endUtc);
    }
}
