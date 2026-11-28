using BepInEx.Logging;

namespace MonkeRip
{
    public static class LogManager
    {
        static ManualLogSource log;

        public static void Init(ManualLogSource source) => log = source;

        public static void Info(string message) => log?.LogInfo(message);
        public static void Warn(string message) => log?.LogWarning(message);
        public static void Error(string message) => log?.LogError(message);
    }
}
