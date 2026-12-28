namespace LGSTrayHID
{
    /// <summary>
    /// Optional log for diagnosing devices that are not detected, enabled by <c>diagnosticLog</c> in appsettings.toml
    /// </summary>
    internal static class DiagnosticLog
    {
        private const string LOG_FILE = "LGSTrayHID.log";
        private const long MAX_LOG_SIZE = 5 * 1024 * 1024;
        private static readonly object _lock = new();

        public static void Write(string message)
        {
#if DEBUG
            Console.WriteLine(message);
#endif
            if (!GlobalSettings.settings.DiagnosticLog) { return; }

            try
            {
                lock (_lock)
                {
                    string logFile = Path.Combine(AppContext.BaseDirectory, LOG_FILE);
                    if (new FileInfo(logFile) is { Exists: true, Length: > MAX_LOG_SIZE })
                    {
                        File.Move(logFile, $"{logFile}.old", true);
                    }

                    File.AppendAllText(
                        logFile,
                        $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}"
                    );
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
