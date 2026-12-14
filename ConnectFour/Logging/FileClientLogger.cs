using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace ConnectFour.Logging
{
    public sealed class FileClientLogger : IClientLogger
    {
        private readonly object _syncLock = new();
        private readonly bool _writeToConsole;
        private readonly LogLevel _minimumLevel;
        private StreamWriter? _writer;
        private bool _disposed;

        public string LogFilePath { get; }

        public FileClientLogger(
            string? logDirectory = null,
            LogLevel minimumLevel = LogLevel.Info,
            bool writeToConsole = true)
        {
            _minimumLevel = minimumLevel;
            _writeToConsole = writeToConsole;
            LogFilePath = InitializeWriter(logDirectory);
        }

        private string InitializeWriter(string? requestedDirectory)
        {
            string fileName = $"client_{DateTime.Now:yyyyMMdd_HHmmss}_{Environment.ProcessId}.log";

            string[] candidateDirectories = string.IsNullOrWhiteSpace(requestedDirectory)
                ? new[]
                {
                    Path.Combine(Environment.CurrentDirectory, "logs"),
                    Path.Combine(AppContext.BaseDirectory, "logs"),
                    Path.Combine(Path.GetTempPath(), "ConnectFour", "logs")
                }
                : new[]
                {
                    requestedDirectory,
                    Path.Combine(Path.GetTempPath(), "ConnectFour", "logs")
                };

            foreach (string dir in candidateDirectories)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    string fullPath = Path.Combine(dir, fileName);
                    var stream = new FileStream(fullPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                    {
                        AutoFlush = true
                    };
                    return fullPath;
                }
                catch
                {
                    // Try next fallback location if current directory is not writable
                }
            }

            return string.Empty;
        }

        public void Log(LogLevel level, string category, string message)
        {
            if (level < _minimumLevel)
            {
                return;
            }

            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            string levelTag = level switch
            {
                LogLevel.Debug => "DEBUG",
                LogLevel.Info => "INFO",
                LogLevel.Warning => "WARN",
                LogLevel.Error => "ERROR",
                _ => "INFO"
            };

            string safeCategory = string.IsNullOrWhiteSpace(category) ? "CLIENT" : category.Trim();
            string line = $"[{timestamp}] [{levelTag}] [{safeCategory}] {SanitizeSingleLine(message)}";

            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (_writeToConsole)
                {
                    try
                    {
                        Console.WriteLine(line);
                    }
                    catch
                    {
                        // Ignore console output failures on GUI-only hosts
                    }
                }

                if (_writer != null)
                {
                    try
                    {
                        _writer.WriteLine(line);
                    }
                    catch
                    {
                        // Logging errors must never crash the client
                    }
                }
            }
        }

        public void Debug(string category, string message) => Log(LogLevel.Debug, category, message);

        public void Info(string category, string message) => Log(LogLevel.Info, category, message);

        public void Warning(string category, string message) => Log(LogLevel.Warning, category, message);

        public void Error(string category, string message, Exception? exception = null)
        {
            string fullMessage = exception != null
                ? $"{message} | Exception: {exception.GetType().Name}: {exception.Message}"
                : message;
            Log(LogLevel.Error, category, fullMessage);
        }

        private static string SanitizeSingleLine(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (c == '\r' || c == '\n')
                {
                    sb.Append(' ');
                }
                else if (!char.IsControl(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        public void Dispose()
        {
            lock (_syncLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                try
                {
                    _writer?.Flush();
                    _writer?.Dispose();
                }
                catch
                {
                    // Ignore disposal errors
                }
                _writer = null;
            }
        }
    }
}
