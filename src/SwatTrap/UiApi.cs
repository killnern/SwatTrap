using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using SwatTrap.Core;
using SwatTrap.Core.Activity;
using SwatTrap.Core.Textures;

namespace SwatTrap;

/// <summary>
/// Мост между веб-интерфейсом и логикой SwatTrap.
/// Запрос со страницы: { id, m: "метод", p: {параметры} } → ответ { id, ok: true, r } или { id, ok: false, e: "текст" }.
/// Ничего из логики здесь не переписано — только вызовы того, что уже есть в Core.
/// </summary>
public sealed class UiApi
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly ShellWindow _window;
    private readonly string? _launchUri;
    private bool _busy;
    private bool _packsInstalled;

    public UiApi(ShellWindow window, string? launchUri)
    {
        _window = window;
        _launchUri = launchUri;
    }

    private sealed class UiError(string message) : Exception(message);

    public async void Handle(string json)
    {
        long id = 0;
        string method = "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            id = root.GetProperty("id").GetInt64();
            method = root.GetProperty("m").GetString() ?? "";
            var p = root.TryGetProperty("p", out var pe) ? pe.Clone() : default;
            var result = await CallAsync(method, p);
            _window.PostRaw(JsonSerializer.Serialize(new { id, ok = true, r = result }, Json));
        }
        catch (Exception ex)
        {
            if (ex is not UiError)
                Log.Write($"UI {method}: {ex}");
            _window.PostRaw(JsonSerializer.Serialize(new { id, ok = false, e = ex.Message }, Json));
        }
    }

    private static string Str(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";

    private static bool Bool(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private async Task<object?> CallAsync(string m, JsonElement p)
    {
        switch (m)
        {
            case "getState": return GetState();

            // ── Окно ──
            case "win.drag": _window.BeginNonClientDrag(2); return null;
            case "win.resize": _window.BeginNonClientDrag((int)p.GetProperty("hit").GetInt32()); return null;
            case "win.min": _window.WindowState = System.Windows.WindowState.Minimized; return null;
            case "win.max": _window.ToggleMaximize(); return null;
            case "win.close": _window.ForceClose(); return null;
            case "win.tray": _window.HideToTray(); return null;
            case "log": Log.Write("UI: " + Str(p, "text")); return null;

            // ── Запуск ──
            case "launch": return await LaunchAsync(Str(p, "uri") is { Length: > 0 } u ? u : null);
            case "launchFromSite": return await LaunchAsync(_launchUri ?? throw new UiError("Нет ссылки запуска"));

            // ── FastFlags ──
            case "flags.save": return SaveFlags(Str(p, "json"));

            // ── Моды ──
            case "mods.set":
            {
                var s = Settings.Load();
                var name = Str(p, "name");
                s.EnabledMods.Remove(name);
                if (Bool(p, "on")) s.EnabledMods.Add(name);
                s.Save();
                return null;
            }
            case "mods.import":
            {
                var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка с паком (структура как у клиента Roblox)" };
                if (dialog.ShowDialog(_window) != true) return null;
                var name = PackManager.ImportPack(dialog.FolderName);
                EnableMod(name);
                return name;
            }

            // ── Текстуры ──
            case "tex.pick":
            {
                var slot = TextureSlots.All.First(s => s.Id == Str(p, "id"));
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = slot.Title,
                    Filter = "Картинки|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.tif;*.tiff|Все файлы|*.*",
                };
                if (dialog.ShowDialog(_window) != true) return false;
                // Сжатие DXT занимает секунду-другую — не блокируем окно.
                await Task.Run(() => PackManager.SetCustomTexture(slot, dialog.FileName));
                EnableMod(PackManager.CustomPackName);
                return true;
            }
            case "tex.reset":
                PackManager.ResetCustomTexture(TextureSlots.All.First(s => s.Id == Str(p, "id")));
                return null;

            // ── История ──
            case "history.clear": GameHistory.Clear(); return null;

            // ── Статистика ──
            case "stats": return Playtime.GetSummary();
            case "stats.clear": Playtime.Clear(); return null;

            // ── Очистка ──
            case "clean.scan": return await Task.Run(() => new { items = Cleaner.Scan(), robloxRunning = MultiInstance.RunningClients() > 0 });
            case "clean.run":
            {
                var ids = p.GetProperty("ids").EnumerateArray().Select(x => x.GetString() ?? "").ToList();
                bool running = MultiInstance.RunningClients() > 0;
                long freed = await Task.Run(() => Cleaner.Clean(ids, running));
                return new { freed, robloxRunning = running };
            }

            // ── Экран загрузки Roblox ──
            case "loading.set":
                if (Bool(p, "on"))
                {
                    LoadingScreen.Apply();
                    EnableMod(PackManager.CustomPackName);
                }
                else LoadingScreen.Reset();
                return null;

            // ── Тема: своя картинка фона ──
            case "theme.pick":
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Картинка для фона", Filter = "Картинки|*.png;*.jpg;*.jpeg;*.webp;*.bmp" };
                if (dialog.ShowDialog(_window) != true) return null;
                var info = new FileInfo(dialog.FileName);
                if (info.Length > 25 * 1024 * 1024) throw new UiError("Картинка больше 25 МБ.");
                Directory.CreateDirectory(ThemeDir);
                foreach (var old in Directory.GetFiles(ThemeDir, "bg.*")) File.Delete(old);
                File.Copy(dialog.FileName, Path.Combine(ThemeDir, "bg" + info.Extension.ToLowerInvariant()));
                return ThemeBackground();
            }
            case "theme.bg": return ThemeBackground();

            // ── Настройки ──
            case "settings.set": return SetSetting(Str(p, "key"), p.GetProperty("value"));

            // ── Профили ──
            case "profile.save":
            {
                var name = Str(p, "name").Trim();
                if (name.Length == 0) throw new UiError("Пустое название");
                var s = Settings.Load();
                s.Profiles.RemoveAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                s.Profiles.Add(new Profile
                {
                    Name = name,
                    FastFlags = new Dictionary<string, string>(s.FastFlags),
                    EnabledMods = s.EnabledMods.ToList(),
                    CustomFont = s.CustomFont,
                });
                s.Save();
                return null;
            }
            case "profile.apply":
            {
                var s = Settings.Load();
                var profile = s.Profiles.FirstOrDefault(x => x.Name == Str(p, "name")) ?? throw new UiError("Профиль не найден");
                s.FastFlags = new Dictionary<string, string>(profile.FastFlags);
                s.EnabledMods = profile.EnabledMods.ToList();
                s.CustomFont = profile.CustomFont;
                s.Save();
                return null;
            }
            case "profile.delete":
            {
                var s = Settings.Load();
                s.Profiles.RemoveAll(x => x.Name == Str(p, "name"));
                s.Save();
                return null;
            }

            // ── Шрифт ──
            case "font.pick":
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Шрифт", Filter = "Шрифты|*.ttf;*.otf" };
                if (dialog.ShowDialog(_window) != true) return false;
                var s = Settings.Load();
                s.CustomFont = FontManager.Import(dialog.FileName, Str(p, "scope") == "all" ? FontScope.All : FontScope.Interface);
                s.Save();
                return true;
            }
            case "fonts.catalog":
                try { return await GoogleFonts.CatalogAsync(); }
                catch (InvalidOperationException ex) { throw new UiError(ex.Message); }
            case "fonts.roblox": return RobloxFonts.List();
            case "fonts.robloxData":
                try { return Convert.ToBase64String(await File.ReadAllBytesAsync(RobloxFonts.FilePath(Str(p, "file")))); }
                catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { throw new UiError(ex.Message); }
            case "fonts.robloxInstall":
            {
                string path;
                try { path = RobloxFonts.FilePath(Str(p, "file")); }
                catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) { throw new UiError(ex.Message); }
                var s = Settings.Load();
                s.CustomFont = FontManager.Import(path, Str(p, "scope") == "all" ? FontScope.All : FontScope.Interface);
                s.Save();
                return s.CustomFont.DisplayName;
            }
            case "fonts.install":
            {
                string file;
                try
                {
                    int weight = p.ValueKind == JsonValueKind.Object && p.TryGetProperty("weight", out var w) && w.TryGetInt32(out var wi) ? wi : 400;
                    file = await GoogleFonts.DownloadAsync(Str(p, "family"), weight);
                }
                catch (Exception ex) when (ex is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidOperationException or ArgumentException)
                {
                    throw new UiError("Не удалось скачать шрифт: " + ex.Message);
                }
                var s = Settings.Load();
                s.CustomFont = FontManager.Import(file, Str(p, "scope") == "all" ? FontScope.All : FontScope.Interface);
                s.Save();
                return s.CustomFont.DisplayName;
            }
            case "font.scope":
            {
                var s = Settings.Load();
                if (s.CustomFont != null)
                {
                    s.CustomFont.Scope = Str(p, "scope") == "all" ? FontScope.All : FontScope.Interface;
                    s.Save();
                }
                return null;
            }
            case "font.reset":
            {
                var s = Settings.Load();
                s.CustomFont = null;
                s.Save();
                return null;
            }

            // ── Курсоры и звуки ──
            case "cursor.set":
                FileSlots.ApplyCursorSet(Str(p, "name"));
                EnableMod(PackManager.CustomPackName);
                return null;
            case "slot.pick":
            {
                var slot = FindSlot(Str(p, "id"));
                var dialog = new Microsoft.Win32.OpenFileDialog { Title = slot.Title, Filter = slot.Filter };
                if (dialog.ShowDialog(_window) != true) return false;
                FileSlots.SetFile(slot, dialog.FileName);
                EnableMod(PackManager.CustomPackName);
                return true;
            }
            case "slot.preset":
            {
                var slot = FindSlot(Str(p, "id"));
                var version = State.Load().InstalledVersion ?? throw new UiError("Клиент ещё не установлен");
                var source = FileSlots.ClassicOof.ResolveSource(version)
                             ?? throw new UiError("В этой версии клиента нет нужного файла.");
                // Копируем во временный файл: исходник в папке клиента могут заменить моды.
                var temp = Path.Combine(Path.GetTempPath(), "swattrap_" + Path.GetFileName(source));
                File.Copy(source, temp, overwrite: true);
                FileSlots.SetFile(slot, temp);
                File.Delete(temp);
                EnableMod(PackManager.CustomPackName);
                return null;
            }
            case "slot.reset":
                FileSlots.ResetFile(FindSlot(Str(p, "id")));
                return null;

            // ── Протокол ──
            case "protocol.register":
            {
                var self = Environment.ProcessPath ?? throw new UiError("Не найден путь к SwatTrap.exe");
                ProtocolRegistrar.Register(self, State.Load());
                var s = Settings.Load();
                s.KeepDefaultRoblox = true;
                s.Save();
                return null;
            }
            case "protocol.decline":
            {
                // «Нет» на первом запуске: если ссылки уже наши (старая копия), отдаём их прежней программе.
                var st = State.Load();
                if (st.PreviousProtocolCommand != null && !ProtocolRegistrar.IsOurs(st.PreviousProtocolCommand)
                    && ProtocolRegistrar.IsOurs(ProtocolRegistrar.GetCurrentCommand("roblox-player")))
                    ProtocolRegistrar.Restore(st);
                var s = Settings.Load();
                s.KeepDefaultRoblox = false;
                s.Save();
                return null;
            }
            case "protocol.restore":
            {
                ProtocolRegistrar.Restore(State.Load());
                var s = Settings.Load();
                s.KeepDefaultRoblox = false;
                s.Save();
                return null;
            }

            // ── Папки ──
            case "open":
            {
                var path = Str(p, "what") switch
                {
                    "mods" => Paths.Mods,
                    "logs" => Paths.Logs,
                    _ => Paths.Base,
                };
                Paths.EnsureCreated();
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                return null;
            }

            default:
                throw new UiError($"Неизвестный метод {m}");
        }
    }

    private static string ThemeDir => Path.Combine(Paths.Base, "Theme");

    /// <summary>Своя картинка фона как data: URL (страница не видит файлы вне папки ui).</summary>
    private static string? ThemeBackground()
    {
        if (!Directory.Exists(ThemeDir)) return null;
        var file = Directory.GetFiles(ThemeDir, "bg.*").FirstOrDefault();
        if (file == null) return null;
        var mime = Path.GetExtension(file) switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".bmp" => "image/bmp",
            _ => "image/jpeg",
        };
        return $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(file))}";
    }

    private static FileSlot FindSlot(string id) =>
        FileSlots.Sounds.Concat(FileSlots.Cursors).FirstOrDefault(s => s.Id == id) ?? throw new UiError("Нет такого слота");

    private static void EnableMod(string name)
    {
        var s = Settings.Load();
        if (!s.EnabledMods.Contains(name))
        {
            s.EnabledMods.Add(name);
            s.Save();
        }
    }

    // ───────────── Запуск ─────────────

    private async Task<object> LaunchAsync(string? uri)
    {
        if (_busy) throw new UiError("Запуск уже идёт");
        _busy = true;
        try
        {
            var progress = new Progress<LauncherProgress>(pr =>
                _window.Post("progress", new { status = pr.Status, percent = pr.Percent }));
            var started = DateTime.Now;
            var launcher = new Launcher();
            var roblox = await launcher.LaunchAsync(uri, progress);
            App.BoostPriority(roblox);
            App.Current.BeginSessionMonitor(roblox, started);
            if (launcher.Warning != null)
                ToastWindow.Show("Несколько Roblox", launcher.Warning);
            var s = Settings.Load();
            // Что делать с окном после запуска: спрятать в трей (режим игры), закрыть или оставить.
            // Макросу нужен живой SwatTrap: вместо закрытия уходим в трей.
            var after = (s.HideToTray || s.MacroEnabled) && roblox != null ? "tray" : s.CloseOnLaunch ? "close" : "stay";
            return new { warning = launcher.Warning, closeOnLaunch = after == "close", afterLaunch = after };
        }
        catch (Exception ex)
        {
            Log.Write($"Ошибка запуска: {ex}");
            throw new UiError(ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    // ───────────── FastFlags ─────────────

    private static object SaveFlags(string text)
    {
        var flags = new Dictionary<string, string>();
        text = text.Trim();
        if (text.Length > 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    throw new UiError("Ошибка в JSON: нужен объект { \"Флаг\": значение }");
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    flags[prop.Name] = prop.Value.ValueKind switch
                    {
                        JsonValueKind.String => prop.Value.GetString() ?? "",
                        JsonValueKind.True => "true",
                        JsonValueKind.False => "false",
                        _ => prop.Value.GetRawText(),
                    };
                }
            }
            catch (JsonException ex)
            {
                throw new UiError("Ошибка в JSON: " + ex.Message);
            }
        }
        var s = Settings.Load();
        s.FastFlags = flags;
        s.Save();
        return new { count = flags.Count };
    }

    // ───────────── Настройки ─────────────

    private static object? SetSetting(string key, JsonElement value)
    {
        var s = Settings.Load();
        bool on = value.ValueKind == JsonValueKind.True;
        string? warning = null;
        switch (key)
        {
            case "closeOnLaunch": s.CloseOnLaunch = on; break;
            case "showServerLocation": s.ShowServerLocation = on; break;
            case "discordRpcEnabled": s.DiscordRpcEnabled = on; break;
            case "keepHistory": s.KeepHistory = on; break;
            case "trackPlaytime": s.TrackPlaytime = on; break;
            case "hideToTray": s.HideToTray = on; break;
            case "boostPriority": s.BoostPriority = on; break;
            case "multiInstance":
                s.MultiInstance = on;
                if (on && MultiInstance.RunningClients() > 0 && !MultiInstance.IsHolderRunning())
                    warning = "Сейчас открыт Roblox. Закрой все клиенты — мультизапуск заработает со следующего запуска.";
                break;
            case "discordClientId":
                var id = (value.GetString() ?? "").Trim();
                if (id.Length > 0 && !id.All(char.IsDigit))
                    throw new UiError("Application ID состоит только из цифр.");
                s.DiscordClientId = id;
                break;
            case "macroEnabled": s.MacroEnabled = on; break;
            case "macroTriggerKey":
                s.MacroTriggerKey = value.ValueKind == JsonValueKind.Number ? Math.Clamp(value.GetInt32(), 1, 254) : s.MacroTriggerKey;
                break;
            case "macroKeys":
                var keys = (value.GetString() ?? "").Trim();
                if (keys.Length is 0 or > 16) throw new UiError("Клавиши макроса: от 1 до 16 символов, например io.");
                s.MacroKeys = keys;
                break;
            case "macroDelayMs":
                s.MacroDelayMs = value.ValueKind == JsonValueKind.Number ? Math.Clamp(value.GetInt32(), 0, 1000) : s.MacroDelayMs;
                break;
            default:
                throw new UiError($"Нет настройки {key}");
        }
        s.Save();
        if (key.StartsWith("macro", StringComparison.Ordinal)) KeyMacro.Configure(s);
        return new { warning };
    }

    // ───────────── Состояние для интерфейса ─────────────

    private object GetState()
    {
        if (!_packsInstalled)
        {
            PackManager.InstallBundledPacks();
            _packsInstalled = true;
        }

        var settings = Settings.Load();
        var state = State.Load();
        var installed = state.InstalledVersion != null && ClientInstaller.IsInstalled(state.InstalledVersion);
        var self = Environment.ProcessPath ?? "";
        bool ours = ProtocolRegistrar.IsRegistered(self);

        return new
        {
            appVersion = typeof(UiApi).Assembly.GetName().Version?.ToString(3),
            launchMode = _launchUri != null,
            client = new { version = installed ? state.InstalledVersion : null },
            settings = new
            {
                settings.CloseOnLaunch,
                settings.ShowServerLocation,
                settings.DiscordRpcEnabled,
                settings.DiscordClientId,
                DiscordBuiltIn = DiscordRpc.BuiltInClientId.Length > 0,
                settings.MultiInstance,
                settings.KeepHistory,
                settings.TrackPlaytime,
                settings.HideToTray,
                settings.MacroEnabled,
                settings.MacroTriggerKey,
                settings.MacroKeys,
                settings.MacroDelayMs,
                settings.BoostPriority,
            },
            loadingScreen = new { available = LoadingScreen.Available, on = LoadingScreen.IsOn },
            stats = Playtime.GetSummary(),
            flags = settings.FastFlags,
            presets = FastFlagManager.Presets.Select(x => new { x.Title, x.Description, x.Flags }),
            mods = ModManager.AvailableMods().Select(name => new
            {
                name,
                enabled = settings.EnabledMods.Contains(name),
                custom = name == PackManager.CustomPackName,
            }),
            textures = new[] { TextureSlots.PlasticDetail }.Concat(TextureSlots.SkyFaces).Select(t => new
            {
                t.Id,
                t.Title,
                t.Description,
                custom = PackManager.HasCustomTexture(t),
            }),
            history = GameHistory.Load().Select(h => new
            {
                name = h.Name ?? $"Место {h.PlaceId}",
                h.PlaceId,
                joined = h.JoinedAt.ToLocalTime().ToString("dd.MM HH:mm"),
                minutes = h.LeftAt != null ? (int?)Math.Max(1, (int)(h.LeftAt.Value - h.JoinedAt).TotalMinutes) : null,
                h.Location,
                h.RejoinUri,
                h.GameUri,
            }),
            profiles = settings.Profiles.Select(x => new
            {
                x.Name,
                flags = x.FastFlags.Count,
                mods = x.EnabledMods.Count,
                font = x.CustomFont?.DisplayName,
            }),
            font = settings.CustomFont == null ? null : new
            {
                name = settings.CustomFont.DisplayName,
                scope = settings.CustomFont.Scope == FontScope.All ? "all" : "interface",
            },
            cursorSets = FileSlots.CursorSets(),
            cursors = FileSlots.Cursors.Select(c => new { c.Id, c.Title, custom = PackManager.HasCustomFile(c.ClientPath) }),
            sounds = FileSlots.Sounds.Select(c => new
            {
                c.Id,
                c.Title,
                custom = PackManager.HasCustomFile(c.ClientPath),
                preset = c == FileSlots.DeathSound && installed ? FileSlots.ClassicOof.Title : null,
            }),
            protocol = new
            {
                ours,
                current = ProtocolRegistrar.GetCurrentCommand("roblox-player"),
                previous = state.PreviousProtocolCommand,
                canRestore = ours && state.PreviousProtocolCommand != null && !ProtocolRegistrar.IsOurs(state.PreviousProtocolCommand),
                asked = settings.KeepDefaultRoblox != null,
            },
            multi = new { running = MultiInstance.RunningClients(), holder = MultiInstance.IsHolderRunning() },
            uiSounds = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "ui", "sounds"))
                ? Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "ui", "sounds"), "*.wav").Select(Path.GetFileName)
                : Enumerable.Empty<string?>(),
        };
    }
}
