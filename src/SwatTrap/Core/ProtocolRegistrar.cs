using Microsoft.Win32;

namespace SwatTrap.Core;

/// <summary>
/// Регистрация SwatTrap обработчиком ссылок roblox-player: и roblox: (кнопка «Играть» на сайте).
/// Прежний обработчик (например, Voidstrap) запоминается, чтобы его можно было вернуть.
/// </summary>
public static class ProtocolRegistrar
{
    private static readonly string[] Protocols = { "roblox-player", "roblox" };

    private static string CommandKey(string protocol) => $@"Software\Classes\{protocol}\shell\open\command";

    public static string? GetCurrentCommand(string protocol)
    {
        using var key = Registry.CurrentUser.OpenSubKey(CommandKey(protocol));
        return key?.GetValue(null) as string;
    }

    private static string OwnCommand(string exePath) => $"\"{exePath}\" -player \"%1\"";

    public static bool IsRegistered(string exePath)
    {
        var current = GetCurrentCommand("roblox-player");
        return current != null && current.Contains(exePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Команда принадлежит SwatTrap (любой копии, в том числе старой SwatBlox)?</summary>
    public static bool IsOurs(string? command) =>
        command != null && (command.Contains("SwatTrap.exe", StringComparison.OrdinalIgnoreCase)
                            || command.Contains("SwatBlox.exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// При каждом запуске: если пользователь согласился сделать SwatTrap основным — перерегистрирует,
    /// когда ссылки указывают не на этот exe. Так же «молча» чинит старые пути SwatTrap/SwatBlox.
    /// </summary>
    public static void EnsureDefault()
    {
        try
        {
            var self = Environment.ProcessPath;
            if (self == null || IsRegistered(self) && IsOurs(GetCurrentCommand("roblox"))) return;
            var keep = Settings.Load().KeepDefaultRoblox;
            if (keep == true || keep == null && IsOurs(GetCurrentCommand("roblox-player")))
                Register(self, State.Load());
        }
        catch (Exception ex)
        {
            Log.Write($"Не удалось проверить обработчик ссылок: {ex.Message}");
        }
    }

    public static void Register(string exePath, State state)
    {
        var current = GetCurrentCommand("roblox-player");
        // Запоминаем, кто был до нас — только чужой обработчик (не SwatTrap и не старый SwatBlox).
        if (!IsOurs(current))
        {
            state.PreviousProtocolCommand = current;
            state.PreviousProtocolCommandRoblox = GetCurrentCommand("roblox");
            state.Save();
        }

        foreach (var protocol in Protocols)
            WriteHandler(protocol, OwnCommand(exePath), exePath);

        Log.Write("SwatTrap зарегистрирован обработчиком протоколов");
    }

    /// <summary>Возвращает прежний обработчик (Voidstrap, Bloxstrap или официальный лаунчер).</summary>
    public static bool Restore(State state)
    {
        if (state.PreviousProtocolCommand == null)
            return false;

        WriteHandler("roblox-player", state.PreviousProtocolCommand, null);
        if (state.PreviousProtocolCommandRoblox != null)
            WriteHandler("roblox", state.PreviousProtocolCommandRoblox, null);

        Log.Write($"Возвращён прежний обработчик: {state.PreviousProtocolCommand}");
        return true;
    }

    private static void WriteHandler(string protocol, string command, string? iconExe)
    {
        using var root = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{protocol}");
        root.SetValue(null, $"URL: {protocol} Protocol");
        root.SetValue("URL Protocol", "");

        if (iconExe != null)
        {
            using var icon = root.CreateSubKey("DefaultIcon");
            icon.SetValue(null, $"\"{iconExe}\",0");
        }

        using var cmd = root.CreateSubKey(@"shell\open\command");
        cmd.SetValue(null, command);
    }
}
