using System;

namespace ConnectFour.Logging
{
    public interface IClientLogger : IDisposable
    {
        string LogFilePath { get; }

        void Log(LogLevel level, string category, string message);
        void Debug(string category, string message);
        void Info(string category, string message);
        void Warning(string category, string message);
        void Error(string category, string message, Exception? exception = null);
    }
}
