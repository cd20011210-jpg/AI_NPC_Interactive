using System;
using System.Text;

namespace AI_NPC_Interactive
{
    public sealed class NpcServerSentEvent
    {
        public readonly string EventName;
        public readonly string Data;

        public NpcServerSentEvent(string eventName, string data)
        {
            EventName = eventName;
            Data = data;
        }
    }

    /// <summary>Incremental UTF-8 and SSE decoder. A UTF-8 character or SSE line may span any number of network chunks.</summary>
    public sealed class NpcSseParser
    {
        private readonly Decoder decoder = Encoding.UTF8.GetDecoder();
        private readonly StringBuilder line = new StringBuilder();
        private readonly StringBuilder data = new StringBuilder();
        private readonly char[] characters = new char[8192];
        private string eventName;
        private bool skipNextLineFeed;
        private bool completed;

        public event Action<NpcServerSentEvent> EventReceived;

        public void Feed(byte[] bytes, int length)
        {
            if (completed || bytes == null || length <= 0)
                return;

            int offset = 0;
            while (offset < length)
            {
                decoder.Convert(bytes, offset, length - offset, characters, 0, characters.Length, false,
                    out int bytesUsed, out int charsUsed, out _);
                offset += bytesUsed;
                for (int i = 0; i < charsUsed; i++)
                    ConsumeCharacter(characters[i]);
            }
        }

        public void Complete()
        {
            if (completed)
                return;
            completed = true;
            decoder.Convert(Array.Empty<byte>(), 0, 0, characters, 0, characters.Length, true,
                out _, out int charsUsed, out _);
            for (int i = 0; i < charsUsed; i++)
                ConsumeCharacter(characters[i]);

            if (line.Length > 0)
                ProcessLine();
            DispatchEvent();
        }

        private void ConsumeCharacter(char value)
        {
            if (skipNextLineFeed)
            {
                skipNextLineFeed = false;
                if (value == '\n')
                    return;
            }

            if (value == '\r')
            {
                ProcessLine();
                skipNextLineFeed = true;
            }
            else if (value == '\n')
            {
                ProcessLine();
            }
            else
            {
                line.Append(value);
            }
        }

        private void ProcessLine()
        {
            string value = line.ToString();
            line.Length = 0;

            if (value.Length == 0)
            {
                DispatchEvent();
                return;
            }

            if (value[0] == ':')
                return;

            int separator = value.IndexOf(':');
            string field = separator < 0 ? value : value.Substring(0, separator);
            string fieldValue = separator < 0 ? string.Empty : value.Substring(separator + 1);
            if (fieldValue.StartsWith(" ", StringComparison.Ordinal))
                fieldValue = fieldValue.Substring(1);

            if (field == "data")
            {
                if (data.Length > 0)
                    data.Append('\n');
                data.Append(fieldValue);
            }
            else if (field == "event")
            {
                eventName = fieldValue;
            }
        }

        private void DispatchEvent()
        {
            if (data.Length > 0)
                EventReceived?.Invoke(new NpcServerSentEvent(eventName ?? "message", data.ToString()));
            data.Length = 0;
            eventName = null;
        }
    }
}
