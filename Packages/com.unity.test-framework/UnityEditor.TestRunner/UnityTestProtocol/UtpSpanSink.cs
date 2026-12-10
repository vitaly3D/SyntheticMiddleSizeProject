using UnityEngine.TestRunner.TestProtocol;

namespace UnityEditor.TestTools.TestRunner.UnityTestProtocol
{
    // Writes the span context's spans to the editor log as CustomSpan messages.
    internal class UtpSpanSink : ISpanSink
    {
        readonly IUtpLogger m_Logger;

        public UtpSpanSink(IUtpLogger logger)
        {
            m_Logger = logger;
        }

        public void Write(CustomSpanEvent span)
        {
            if (span.phase == CustomSpanEvent.BeginPhase)
            {
                m_Logger.Log(new CustomSpanMessage
                {
                    Phase = "Begin",
                    Name = span.name,
                    SpanId = span.spanId,
                    ParentSpanId = span.parentSpanId,
                });
                return;
            }

            m_Logger.Log(new CustomSpanMessage
            {
                Phase = span.phase,
                Name = span.name,
                Duration = (long)span.durationMs,
                SpanId = span.spanId,
                ParentSpanId = span.parentSpanId,
                Time = span.endMs is { } endMs ? (long)endMs : 0,
            });
        }
    }
}
