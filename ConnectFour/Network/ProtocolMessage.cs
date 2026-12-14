using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ConnectFour.Network
{
    internal class ProtocolMessage
    {
        public string Command { get; }
        public int? MessageId { get; }
        public IReadOnlyDictionary<string, string> Parameters => _parameters;

        private readonly Dictionary<string, string> _parameters;

        public ProtocolMessage(string command, int? messageId = null, Dictionary<string, string>? parameters = null)
        {
            Command = command.ToUpperInvariant();
            MessageId = messageId;
            _parameters = parameters != null
                ? new Dictionary<string, string>(parameters, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        public string? GetParam(string key) => _parameters.TryGetValue(key, out var val) ? val : null;
        
        public bool TryGetInt(string key, out int result)
        {
            result = 0;
            return _parameters.TryGetValue(key, out var val) && int.TryParse(val, out result);
        }

        public string Serialize()
        {
            var sb = new StringBuilder();
            sb.Append(Command);

            if (MessageId.HasValue)
            {
                sb.Append("|MSGID:").Append(MessageId.Value);
            }

            foreach (var (key, value) in _parameters)
            {
                if (string.Equals(key, "MSGID", StringComparison.OrdinalIgnoreCase))
                {
                    continue; // Skip MSGID parameter if present
                }
                sb.Append("|").Append(key.ToUpperInvariant()).Append(":").Append(value);
            }

            sb.Append("\n");
            return sb.ToString();
        }

        private static bool IsValidCommandName(string command)
        {
            if (string.IsNullOrEmpty(command)) return false;
            foreach (char c in command)
            {
                if (!((c >= 'A' && c <= 'Z') || c == '_'))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsValidKeyName(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            foreach (char c in key)
            {
                if (!((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'))
                {
                    return false;
                }
            }
            return true;
        }

        public static bool TryParse(string rawMessage, out ProtocolMessage? message, out string? errorReason)
        {
            message = null;
            errorReason = null;

            if (string.IsNullOrWhiteSpace(rawMessage))
            {
                errorReason = "Message is empty or whitespace.";
                return false;
            }

            var trimmedMessage = rawMessage.TrimEnd('\r', '\n');
            if (string.IsNullOrWhiteSpace(trimmedMessage))
            {
                errorReason = "Message is empty.";
                return false;
            }

            foreach (char c in trimmedMessage)
            {
                if (char.IsControl(c) || c == '\uFFFD')
                {
                    errorReason = "Message contains invalid control or binary characters.";
                    return false;
                }
            }

            var parts = trimmedMessage.Split('|', StringSplitOptions.None);
            if (parts.Length == 0)
            {
                errorReason = "No parts to parse.";
                return false;
            }

            var command = parts[0].Trim().ToUpperInvariant();
            if (!IsValidCommandName(command))
            {
                errorReason = $"Invalid command name: '{parts[0]}'";
                return false;
            }

            int? messageId = null;
            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 1; i < parts.Length; i++)
            {
                var part = parts[i].Trim();
                if (string.IsNullOrEmpty(part))
                {
                    errorReason = "Empty parameter segment.";
                    return false;
                }

                var colonIndex = part.IndexOf(':');
                if (colonIndex <= 0)
                {
                    errorReason = $"Invalid parameter format: '{part}'";
                    return false;
                }

                var key = part[..colonIndex].Trim().ToUpperInvariant();
                if (!IsValidKeyName(key))
                {
                    errorReason = $"Invalid parameter key: '{key}'";
                    return false;
                }

                var value = colonIndex < part.Length - 1 ? part[(colonIndex + 1)..].Trim() : string.Empty;

                if (key == "MSGID")
                {
                    if (messageId.HasValue)
                    {
                        errorReason = "Duplicate MSGID parameter.";
                        return false;
                    }

                    if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedId))
                    {
                        messageId = parsedId;
                    }
                    else
                    {
                        errorReason = $"Invalid MSGID value: '{value}'";
                        return false;
                    }
                }
                else
                {
                    if (parameters.ContainsKey(key))
                    {
                        errorReason = $"Duplicate parameter key: '{key}'";
                        return false;
                    }
                    parameters[key] = value;
                }
            }

            message = new ProtocolMessage(command, messageId, parameters);
            return true;
        }




    }
}
