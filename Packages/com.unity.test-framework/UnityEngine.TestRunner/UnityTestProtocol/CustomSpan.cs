using System;

namespace UnityEngine.TestTools
{
    // A named timing span, reported to Listener. Without a listener, calls only validate their arguments.
    // Main thread only. The listener picks the parent and decides when an open span is abandoned.
    internal sealed class CustomSpan : IDisposable
    {
        // Set by the test run's reporter.
        internal static ITestRunSpanListener Listener { get; set; }

        ITestRunSpanListener m_Listener;
        string m_Id;

        CustomSpan(ITestRunSpanListener listener, string id)
        {
            m_Listener = listener;
            m_Id = id;
        }

        public static CustomSpan Begin(string name)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A span needs a non-empty name.", nameof(name));
            var listener = Listener;
            return new CustomSpan(listener, listener?.Begin(name));
        }

        // A span measured elsewhere. A time of unspecified kind is treated as UTC.
        public static void Record(string name, DateTime startUtc, DateTime endUtc)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A span needs a non-empty name.", nameof(name));
            var start = ToUtc(startUtc);
            var end = ToUtc(endUtc);
            if (ToUnixMs(end) < ToUnixMs(start))
                throw new ArgumentException("endUtc can't be before startUtc.", nameof(endUtc));
            // Within one millisecond the end can still be ticks before the start, which the listener must not see.
            if (end < start)
                end = start;

            Listener?.Record(name, start, end);
        }

        // Only the first call has an effect. The span ends on the listener it began on.
        public void Dispose()
        {
            var listener = m_Listener;
            var id = m_Id;
            m_Listener = null;
            m_Id = null;
            // Thrown from Dispose, a listener failure would replace the exception leaving the span's using block.
            try
            {
                listener?.End(id);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        static DateTime ToUtc(DateTime time) =>
            time.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : time.ToUniversalTime();

        internal static ulong ToUnixMs(DateTime time)
        {
            var ms = new DateTimeOffset(ToUtc(time)).ToUnixTimeMilliseconds();
            return ms <= 0 ? 0UL : (ulong)ms;
        }
    }
}
