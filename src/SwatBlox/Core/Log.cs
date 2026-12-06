using System.IO;

namespace SwatBlox.Core;

public static class Log
{
    private static readonly object Gate = new();
    private static string? _file;

    public static void Write(string message)
    {
        lock (Gate)
        {
            try
            {
                _file ??= Path.Combine(Paths.Logs, $"SwatBlox_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                Directory.CreateDirectory(Paths.Logs);
                File.AppendAllText(_file, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            }
            catch
            {
                // Лог не должен ронять лаунчер.
            }
        }
    }
}
