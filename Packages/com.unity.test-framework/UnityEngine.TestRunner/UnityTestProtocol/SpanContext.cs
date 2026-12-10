using System;
using System.Collections.Generic;

namespace UnityEngine.TestRunner.TestProtocol
{
    // The spans open in a test run, innermost last. A custom span names the top of the stack as its parent, a test or
    // suite the innermost test or suite. The UTP reporter starts and finishes tests and suites; main thread only.
    internal static class SpanContext
    {
        static readonly Dictionary<string, int> s_IterationIndex = new Dictionary<string, int>();

        static ISpanSink s_Sink;
        static SpanContextState s_State = NewState();

        static bool IsActive => s_Sink != null;

        // The run's own span. It has no parent: the consumer files it under the process that ran it.
        public static string RunSpanId => s_State.runSpanId;

        // The parent for a message that is not a span itself, such as a build; null without a sink or an open span.
        public static string CurrentSpanId => IsActive ? Top()?.spanId : null;

        // For UTF's own tests, which swap the context out and back.
        internal static ISpanSink Sink => s_Sink;

        internal static SpanContextState State => s_State;

        // The editor passes the state its ScriptableSingleton keeps across domain reloads; edits to it need no save.
        public static void Install(SpanContextState state = null, ISpanSink sink = null)
        {
            s_State = state ?? NewState();
            if (string.IsNullOrEmpty(s_State.runSpanId))
                s_State.runSpanId = NewSpanId();

            s_IterationIndex.Clear();
            for (var i = 0; i < s_State.iterations.Count; i++)
            {
                s_IterationIndex[s_State.iterations[i].key] = i;
            }

            s_Sink = sink;
            // A domain reload discards the scopes that would end the custom spans, so they end here, innermost first. One
            // around a test or suite still open gets no End: their lifetimes overlap, which a span tree cannot show.
            var overlapsANode = false;
            for (var i = s_State.frames.Count - 1; i >= 0; i--)
            {
                var frame = s_State.frames[i];
                if (frame.kind == SpanFrameKind.Node)
                {
                    overlapsANode = true;
                    continue;
                }

                s_State.frames.RemoveAt(i);
                if (!overlapsANode && IsActive)
                    WriteEnd(frame);
            }
        }

        // Called once when a run starts, never when it resumes after a domain reload. Whatever is still open was left by
        // a run that did not finish, unless the run is nested in a test of a run still in progress.
        public static void BeginRun()
        {
            if (TopNode() != null)
                return;

            s_State.frames.Clear();
            s_State.iterations.Clear();
            s_IterationIndex.Clear();
        }

        // A test or suite starting, keyed by its unique name. Its frame stays open until FinishNode.
        public static SpanFrame StartNode(string name)
        {
            var frame = new SpanFrame
            {
                kind = SpanFrameKind.Node,
                name = name,
                spanId = NewSpanId(),
                parentSpanId = TopNode()?.spanId ?? RunSpanId,
                iteration = NextIteration(name),
            };
            s_State.frames.Add(frame);
            return frame;
        }

        // Custom spans still open inside the node stop being parents. A node that never started, such as a child of a
        // fixture whose one-time setup failed, gets a frame of its own under the innermost open node.
        public static SpanFrame FinishNode(string name)
        {
            var index = IndexOfNode(name);
            if (index < 0)
                return new SpanFrame { kind = SpanFrameKind.Node, name = name, spanId = NewSpanId(), parentSpanId = TopNode()?.spanId ?? RunSpanId };

            var frame = s_State.frames[index];
            s_State.frames.RemoveRange(index, s_State.frames.Count - index);
            return frame;
        }

        // Returns the span id to end it with, or null without a sink.
        public static string BeginCustom(string name)
        {
            if (!IsActive)
                return null;

            var frame = new SpanFrame
            {
                kind = SpanFrameKind.Custom,
                name = name,
                spanId = NewSpanId(),
                parentSpanId = Top()?.spanId,
                startMs = NowMs(),
            };
            s_Sink.Write(new CustomSpanEvent
            {
                phase = CustomSpanEvent.BeginPhase,
                name = frame.name,
                spanId = frame.spanId,
                parentSpanId = frame.parentSpanId,
            });
            s_State.frames.Add(frame);
            return frame.spanId;
        }

        // Custom spans still open inside it stop being parents; tests and suites begun inside it stay open. A span no
        // longer on the stack was abandoned and gets no End, and so is one ended while a test or suite begun inside it
        // is open: their lifetimes overlap, which a span tree cannot show.
        public static void EndCustom(string spanId)
        {
            var index = IndexOfSpan(spanId);
            if (index < 0)
                return;

            var frame = s_State.frames[index];
            var overlapsANode = false;
            for (var i = s_State.frames.Count - 1; i >= index; i--)
            {
                if (s_State.frames[i].kind == SpanFrameKind.Custom)
                    s_State.frames.RemoveAt(i);
                else
                    overlapsANode = true;
            }

            if (!overlapsANode)
                WriteEnd(frame);
        }

        static void WriteEnd(SpanFrame frame)
        {
            var nowMs = NowMs();
            // Thrown from Dispose, a sink failure would replace the exception leaving the span's using block.
            try
            {
                s_Sink.Write(new CustomSpanEvent
                {
                    phase = CustomSpanEvent.EndPhase,
                    name = frame.name,
                    spanId = frame.spanId,
                    parentSpanId = frame.parentSpanId,
                    durationMs = nowMs > frame.startMs ? nowMs - frame.startMs : 0,
                });
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        // A span measured elsewhere, as one Complete message: its end and its duration.
        public static void RecordCustom(string name, ulong startMs, ulong endMs)
        {
            if (!IsActive)
                return;

            s_Sink.Write(new CustomSpanEvent
            {
                phase = CustomSpanEvent.CompletePhase,
                name = name,
                spanId = NewSpanId(),
                parentSpanId = Top()?.spanId,
                endMs = endMs,
                durationMs = endMs - startMs,
            });
        }

        static SpanFrame Top()
        {
            var frames = s_State.frames;
            return frames.Count == 0 ? null : frames[frames.Count - 1];
        }

        static SpanFrame TopNode()
        {
            var frames = s_State.frames;
            for (var i = frames.Count - 1; i >= 0; i--)
            {
                if (frames[i].kind == SpanFrameKind.Node)
                    return frames[i];
            }

            return null;
        }

        static int IndexOfNode(string name)
        {
            var frames = s_State.frames;
            for (var i = frames.Count - 1; i >= 0; i--)
            {
                if (frames[i].kind == SpanFrameKind.Node && frames[i].name == name)
                    return i;
            }

            return -1;
        }

        static int IndexOfSpan(string spanId)
        {
            var frames = s_State.frames;
            for (var i = frames.Count - 1; i >= 0; i--)
            {
                if (frames[i].kind == SpanFrameKind.Custom && frames[i].spanId == spanId)
                    return i;
            }

            return -1;
        }

        // Returns the count before this increment.
        static int NextIteration(string name)
        {
            var iterations = s_State.iterations;
            if (!s_IterationIndex.TryGetValue(name, out var index))
            {
                s_IterationIndex[name] = iterations.Count;
                iterations.Add(new SpanIterationEntry { key = name, count = 1 });
                return 0;
            }

            var count = iterations[index].count;
            iterations[index] = new SpanIterationEntry { key = name, count = count + 1 };
            return count;
        }

        static string NewSpanId() => Guid.NewGuid().ToString();

        static ulong NowMs() => (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        static SpanContextState NewState() => new SpanContextState { runSpanId = NewSpanId() };
    }
}
