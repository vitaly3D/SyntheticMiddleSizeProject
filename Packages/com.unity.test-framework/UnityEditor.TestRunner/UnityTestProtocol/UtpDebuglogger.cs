using System;
using UnityEngine;
using UnityEngine.TestRunner.TestProtocol;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    internal class UtpDebugLogger : IUtpLogger
    {
        internal const string UtpPrefix = "\n##utp:";

        static readonly int s_ProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;

        public void Log(UtpMessage msg)
        {
            // A recorded span arrives with its end time already set, which is 0 for a span ending at or before the epoch.
            if (msg.Time == 0 && msg is not CustomSpanMessage { Phase: CustomSpanEvent.CompletePhase })
                msg.Time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            msg.ProcessId = s_ProcessId;
            var msgJson = UtpJson.Serialize(msg);
            Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}{1}", UtpPrefix, msgJson);
        }
    }
}
