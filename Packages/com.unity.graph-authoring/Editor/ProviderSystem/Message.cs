using System;

namespace Unity.GraphAuthoring.Editor.ProviderSystem
{
    // Values match UnityEditor.MessageType, which has an extra 'None', so a cast converts between them.
    internal enum MessageSeverity
    {
        Info = 1,
        Warning = 2,
        Error = 3,
    }

    internal readonly struct Message : IEquatable<Message>
    {
        public string Text { get; }
        public MessageSeverity Severity { get; }

        public string Subject { get; }

        internal Message(string text, MessageSeverity severity, string subject = null)
        {
            Text = text;
            Severity = severity;
            Subject = subject;
        }

        public bool Equals(Message other) => Text == other.Text && Severity == other.Severity && Subject == other.Subject;
        public override bool Equals(object obj) => obj is Message other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Text, Severity, Subject);

        public override string ToString() => Subject == null ? $"{Severity}: {Text}" : $"{Severity} ({Subject}): {Text}";
    }
}
