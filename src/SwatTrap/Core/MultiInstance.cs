using System.Diagnostics;

namespace SwatTrap.Core;

/// <summary>
/// Несколько клиентов Roblox одновременно.
///
/// Roblox держит один экземпляр через именованные объекты ROBLOX_singletonMutex / ROBLOX_singletonEvent.
/// Если их заранее создаст и удержит другой процесс, новые клиенты не закрывают уже открытые.
/// Работает, только если к моменту запуска ни один Roblox не открыт. Roblox может сломать это обновлением.
///
/// Объекты держит отдельный фоновый процесс SwatTrap (--hold-singleton): он живёт, пока открыт хоть один клиент.
/// </summary>
public static class MultiInstance
{
    public const string HolderArg = "--hold-singleton";

    private const string HolderMutexName = "SwatTrap-MultiInstanceHolder";
    private const string RobloxMutexName = "ROBLOX_singletonMutex";
    private const string RobloxEventName = "ROBLOX_singletonEvent";
    private const string RobloxProcessName = "RobloxPlayerBeta";

    public static int RunningClients() => Process.GetProcessesByName(RobloxProcessName).Length;

    public static bool IsHolderRunning()
    {
        try
        {
            Mutex.OpenExisting(HolderMutexName).Dispose();
            return true;
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    /// <summary>
    /// Вызывается перед запуском клиента. Возвращает текст предупреждения, если мультизапуск сейчас невозможен.
    /// </summary>
    public static async Task<string?> EnsureHolderAsync()
    {
        if (IsHolderRunning())
            return null;

        if (RunningClients() > 0)
            return "Чтобы открыть несколько Roblox, сначала закрой все уже открытые клиенты и запусти заново через SwatTrap.";

        var self = Environment.ProcessPath;
        if (self == null)
            return "Не удалось найти SwatTrap.exe для фонового процесса.";

        Process.Start(new ProcessStartInfo(self, HolderArg) { UseShellExecute = false, CreateNoWindow = true });

        // Ждём, пока держатель займёт объекты — иначе первый клиент успеет занять их сам.
        for (int i = 0; i < 30; i++)
        {
            if (IsHolderRunning())
                return null;
            await Task.Delay(100);
        }
        return "Фоновый процесс мультизапуска не стартовал.";
    }

    /// <summary>
    /// Тело фонового процесса: держит объекты Roblox, пока открыты клиенты.
    /// Mutex принадлежит потоку, поэтому всё выполняется в одном выделенном потоке, без await.
    /// </summary>
    public static Task<int> RunHolderAsync()
    {
        var result = new TaskCompletionSource<int>();
        var thread = new Thread(() =>
        {
            try { result.SetResult(RunHolder()); }
            catch (Exception ex)
            {
                Log.Write($"Мультизапуск: ошибка держателя: {ex}");
                result.SetResult(1);
            }
        }) { IsBackground = true, Name = "SwatTrap singleton holder" };
        thread.Start();
        return result.Task;
    }

    private static int RunHolder()
    {
        using var holder = new Mutex(true, HolderMutexName, out bool createdHolder);
        if (!createdHolder)
            return 0; // уже есть другой держатель

        using var robloxMutex = new Mutex(true, RobloxMutexName, out bool createdMutex);
        using var robloxEvent = new EventWaitHandle(false, EventResetMode.ManualReset, RobloxEventName, out bool createdEvent);
        if (!createdMutex)
        {
            Log.Write("Мультизапуск: ROBLOX_singletonMutex уже занят — Roblox был открыт раньше");
            return 1;
        }
        Log.Write($"Мультизапуск: объекты заняты (event новый: {createdEvent})");

        // Даём первому клиенту время запуститься, потом ждём, пока закроются все.
        var deadline = DateTime.UtcNow.AddMinutes(3);
        bool seenClient = false;
        int emptyChecks = 0;
        while (true)
        {
            Thread.Sleep(3000);
            int count = RunningClients();
            if (count > 0)
            {
                seenClient = true;
                emptyChecks = 0;
                continue;
            }

            if (!seenClient && DateTime.UtcNow > deadline)
                break; // клиент так и не появился
            if (seenClient && ++emptyChecks >= 3)
                break; // все клиенты закрыты ~9 секунд
        }

        Log.Write("Мультизапуск: клиентов нет, освобождаю объекты");
        robloxMutex.ReleaseMutex();
        holder.ReleaseMutex();
        return 0;
    }
}
