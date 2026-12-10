using System;
using System.Collections.Generic;

namespace UnityEngine.TestRunner.TestProtocol
{
    internal enum SpanFrameKind
    {
        Node,
        Custom,
    }

    // A test or suite (Node), or a framework or user span (Custom), open on the span stack.
    [Serializable]
    internal class SpanFrame
    {
        public SpanFrameKind kind;
        // A test's unique name, or a custom span's name.
        public string name;
        public string spanId;
        public string parentSpanId;
        public int iteration;
        // A custom span's start, Unix epoch milliseconds, for its End's duration.
        public ulong startMs;
    }

    [Serializable]
    internal struct SpanIterationEntry
    {
        public string key;
        public int count;
    }

    // Everything the span context needs to carry across a domain reload. Unity can't serialize a Dictionary.
    [Serializable]
    internal class SpanContextState
    {
        public string runSpanId;
        public List<SpanFrame> frames = new List<SpanFrame>();
        public List<SpanIterationEntry> iterations = new List<SpanIterationEntry>();
    }

    internal struct CustomSpanEvent
    {
        public const string BeginPhase = "Begin";
        public const string EndPhase = "End";
        public const string CompletePhase = "Complete";

        public string phase;
        public string name;
        public string spanId;
        public string parentSpanId;
        // Set only on a Complete span: its end, Unix epoch milliseconds.
        public ulong? endMs;
        // Set on an End or a Complete span, in milliseconds.
        public ulong durationMs;
    }

    // Writes span messages. Installed only when the run reports over the Unity Test Protocol.
    internal interface ISpanSink
    {
        void Write(CustomSpanEvent span);
    }
}
