using System;

namespace ConnectFour.Logging
{
    public sealed class NullClientLogger : IClientLogger
    {
        public static NullClientLogger Instance { get; } = new();

        public string LogFilePath => string.Empty;

        private NullClientLogger() { }

        public void Log(LogLevel level, string category, string message) { }
        public void Debug(string category, string message) { }
        public void Info(string category, string message) { }
        public void Warning(string category, string message) { }
        public void Error(string category, string message, Exception? exception = null) { }
        public void Dispose() { }
    }
}
