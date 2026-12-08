# LocoSwap — аудит после перехода с .NET Framework 4.8 на .NET 8

> Рабочий документ для постепенного исправления в отдельных чатах.
> Составлен по результатам чтения всего кода проекта и эмпирических проверок.

## 0. Метаданные

| Параметр | Значение |
|---|---|
| Проект | `LocoSwap` (WPF) |
| Ветка / HEAD на момент аудита | `dev`, `2ed27e1` («Фикс открывания папок в проводнике») |
| TFM | `net8.0-windows` (`LocoSwap/LocoSwap.csproj:4`) |
| Версия | `1.6.1.0` (`LocoSwap/Properties/AssemblyInfo.cs:52-53`) |
| Сборка | `dotnet build LocoSwap\LocoSwap.csproj` — Debug и Release чисто, 0 ошибок, 0 предупреждений |
| Запуск для проверки | `LocoSwap\bin\Debug\net8.0-windows\LocoSwap.exe` |
| Деплой | framework-dependent, требует **.NET 8 Desktop Runtime** (`LocoSwap.runtimeconfig.json`) |

### Что уже сделано (не переделывать)

Коммит `2ed27e1` — кнопка «Открыть папку сценария» (`MainWindow.xaml.cs`, `OpenScenarioDirButton_Click` + новый `OpenDirectory`):

- папка открывается через `explorer.exe` с `UseShellExecute = true`;
- для сценария из `.ap` (нет своей папки) открывается папка, где лежит `.ap`;
- ошибки логируются и показываются `MessageBox` (больше не «тихий» выход).

Важная деталь для будущих правок в `MainWindow.xaml.cs`:
в этом файле **нельзя** писать `Language.Resources.*` — `Language` резолвится в `System.Windows.Markup.XmlLanguage` (ошибка CS1061). Используйте `LocoSwap.Language.Resources.*` (см. `Delete_Scenarios_Click`).

### Номера строк

Все ссылки `файл:строка` актуальны для HEAD `2ed27e1` и могут смещаться после правок. Ориентируйтесь на имена методов/классов.

---

## 1. Подтверждённые факты (воспроизведено)

### 1.1 `Process.Start` с путём к папке на .NET 8 бросает исключение

Тестовый проект `net8.0`:

```csharp
try { Process.Start(@"C:\Windows"); Console.WriteLine("OK"); }
catch (Exception e) { Console.WriteLine(e.GetType().FullName + ": " + e.Message); }
```

Вывод:

```
System.ComponentModel.Win32Exception: An error occurred trying to start process 'C:\Windows' with working directory '...'. Отказано в доступе.
```

Причина: в .NET Core/5+ `ProcessStartInfo.UseShellExecute` по умолчанию `false` (в .NET Framework — `true`). Именно это вызвало исходный «тихий вылет».

### 1.2 После миграции сменился идентификатор приложения для настроек

На машине разработчика одновременно лежат:

```
%LOCALAPPDATA%\LocoSwap\LocoSwap.exe_Url_*\1.6.1.0\user.config   ← старые (.NET Framework), до 70 КБ, 31 пресет
%LOCALAPPDATA%\LocoSwap\LocoSwap_Url_*\1.6.1.0\user.config       ← новые (.NET 8)
```

`ApplicationSettingsBase` в .NET 8 строит каталог от `LocoSwap.dll`, а не от `LocoSwap.exe`, поэтому `Settings.Default.Upgrade()` старые файлы не находит. Настройки (TsPath, язык, избранные маршруты, суффикс, пресеты) у пользователей теряются.

### 1.3 Логи лежат в разных местах

`debug.log` пишется относительно текущей рабочей директории (`App.xaml.cs:38`), а `temp` — в `Directory.GetCurrentDirectory()\temp` (`Utilities.cs:14-17`). Наблюдались одновременно:

- `LocoSwap\bin\Release\net8.0-windows\debug.log` (запуск из папки сборки);
- `debug.log` в корне репозитория (запуск с другой рабочей директорией).

Следствие: если приложение запущено из/через другой каталог (ярлык, ассоциация файлов, Steam/TS) — лог и temp уходят в чужую (возможно, незаписываемую) папку, поэтому «ошибок нет».

### 1.4 `App.config` в .NET 8

- файл корректно копируется в `LocoSwap.dll.config` — `ConfigurationManager` его читает;
- `System.Configuration.ConfigurationManager.dll` есть в `Microsoft.WindowsDesktop.App` (проверено), поэтому `Settings` работает без отдельного пакета;
- `<startup supportedRuntime>` и `<bindingRedirect>` — игнорируются.

---

## 2. Критично — класс «тихий вылет»

### C1. `Utilities.OpenManual()` — второй `Process.Start` без shell

- Файл: `LocoSwap/Utilities.cs:183-190` (строка 188).
- Симптом: кнопка «Открыть руководство» ничего не делает; при появлении файла — тихий вылет (как в исходном баге).
- Дополнительно: ищется `LocoSwap_manual.pdf` в текущей директории, а в репозитории лежит только `LocoSwap_manual.docx` (и он не копируется в output).

Как исправить:

```csharp
public static void OpenManual()
{
    var baseDir = AppContext.BaseDirectory;
    string manualFileName = new[] { "LocoSwap_manual.pdf", "LocoSwap_manual.docx" }
        .Select(f => Path.Combine(baseDir, f))
        .FirstOrDefault(File.Exists);

    if (manualFileName == null)
    {
        MessageBox.Show(Language.Resources.msg_manual_not_found, Language.Resources.msg_message,
            MessageBoxButton.OK, MessageBoxImage.Information);
        return;
    }

    Process.Start(new ProcessStartInfo { FileName = manualFileName, UseShellExecute = true });
}
```

(потребуется новый ресурс `msg_manual_not_found` во всех `.resx` + `Resources.Designer.cs`)

Проверка: положить `LocoSwap_manual.pdf` в output, нажать кнопку — открывается просмотрщик; без файла — сообщение, приложение не закрывается.

---

### C2. Глобальный обработчик исключений гасит приложение молча (корень «без ошибок»)

- Файл: `LocoSwap/App.xaml.cs:175-187` (`Current_DispatcherUnhandledException`, `CurrentDomain_UnhandledException`).
- Файл: `LocoSwap/App.xaml.cs:25-28` — **`debug.log` удаляется при каждом старте**.
- Файл: `LocoSwap/App.xaml.cs:35-41` — логгер относительный, без `CloseAndFlush` при выходе.

Как исправить:

1. Не удалять `debug.log` на старте (или архивировать предыдущий: `debug.1.log`, `debug.2.log` …).
2. В обработчике: записать полное исключение, показать `MessageBox`, сбросить лог, затем корректно завершить.

```csharp
private void Current_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
{
    e.Handled = true;

    try
    {
        Log.Error(e.Exception, "Uncaught UI exception");
        Log.CloseAndFlush();
    }
    catch { /* логирование не должно мешать показать ошибку */ }

    try
    {
        MessageBox.Show(
            e.Exception.GetType().Name + ": " + e.Exception.Message + Environment.NewLine +
            Environment.NewLine + "Подробности в debug.log",
            "LocoSwap", MessageBoxButton.OK, MessageBoxImage.Error);
    }
    catch { }

    Current.Shutdown();
}
```

3. Аналогично для `CurrentDomain_UnhandledException` (там `e.ExceptionObject as Exception`).
4. Добавить `OnExit`:

```csharp
protected override void OnExit(ExitEventArgs e)
{
    Log.CloseAndFlush();
    base.OnExit(e);
}
```

Примечания:
- `Log.CloseAndFlush()` закрывает логгер; после этого писать в него нельзя. Если нужен «не убивать процесс» вариант — не закрывать логгер, а `Log.Information("...")` + `Log.CloseAndFlush()` только в `OnExit`.
- `MessageBox` может сам бросить исключение (например, при завершении — `InvalidOperationException`), поэтому `try/catch` обязателен.

Проверка: временно бросить исключение по кнопке → появляется сообщение, в логе есть стек, процесс завершается штатно.

---

### C3. `FileSystemWatcher` — локальная переменная (может быть собран GC)

- Файл: `LocoSwap/MainWindow.xaml.cs:53-62`.
- Симптом: после прохождения сценария в TS (перезапись `SDBCache.bin`) статусы в списке перестают обновляться, пока не перезапустить приложение.
- Причина: watcher создан локально в конструкторе, ссылки из объекта нет; GC может его собрать.

Как исправить: поле класса + подписка/`Dispose` в `Closed`:

```csharp
private FileSystemWatcher _sdbWatcher;

// в конструкторе:
_sdbWatcher = new FileSystemWatcher(Path.Combine(Properties.Settings.Default.TsPath, "Content"))
{
    NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
    Filter = "SDBCache.bin",
    IncludeSubdirectories = false,
    EnableRaisingEvents = true
};
_sdbWatcher.Changed += OnSDBCacheUpdate;
_sdbWatcher.Created += OnSDBCacheUpdate;
```

Плюс `Closed += (s, e) => { _sdbWatcher.EnableRaisingEvents = false; _sdbWatcher.Dispose(); };`

Проверка: открыть LocoSwap, пройти/сохранить сценарий в TS — список обновляется без перезапуска.

---

### C4. `ScenarioDb` — небезопасный общий словарь + NRE

- Файл: `LocoSwap/ScenarioDb.cs:28-47` (статические `scenarioDb`, `dbState`), `50-116` (`ParseScenarioDb`).
- Файл: `LocoSwap/Scenario.cs:50-58` (`Completion` читает словарь из UI).
- Файл: `LocoSwap/Route.cs:211-218` (`ToggleArchive` → `getScenarioDbRouteInfos`).

Проблемы:

1. `Dictionary` пересоздаётся/заполняется в фоновом потоке (`MainWindow.ReadScenarioDb` → `Task.Run`), а читается из UI (фильтр, `Completion`, `LocalizedCompletion`). На .NET 8 чтение во время записи может бросить `InvalidOperationException` → необработанное исключение → молчаливое закрытие (C2).
2. `getScenarioDbInfos` / `getScenarioDbRouteInfos` не проверяют `scenarioDb` на `null` (в `Init` до старта задачи он `null`).
3. Сценарий «Архивировать маршрут» при `dbState != Loaded`: пользователь подтверждает «Да» → `getScenarioDbRouteInfos` → потенциальный NRE.
4. `getScenarioDbRouteInfos` отдаёт ссылку на внутренний словарь — вызывающий код может его менять.

Как исправить (минимально инвазивно):

```csharp
private static readonly object _dbLock = new object();
private static Dictionary<string, Dictionary<string, ScenarioCompletion>> scenarioDb =
    new Dictionary<string, Dictionary<string, ScenarioCompletion>>();

public static ScenarioCompletion getScenarioDbInfos(string routeId, string scenarioId)
{
    lock (_dbLock)
    {
        if (scenarioDb.TryGetValue(routeId, out var scenarios) &&
            scenarios.TryGetValue(scenarioId, out var completion))
            return completion;

        return dbState == DBState.Loaded ? ScenarioCompletion.NotInDB : ScenarioCompletion.Unknown;
    }
}

public static Dictionary<string, ScenarioCompletion> getScenarioDbRouteInfos(string routeId)
{
    lock (_dbLock)
    {
        return scenarioDb.TryGetValue(routeId, out var scenarios)
            ? new Dictionary<string, ScenarioCompletion>(scenarios)   // копия!
            : new Dictionary<string, ScenarioCompletion>();
    }
}
```

`ParseScenarioDb`: собирать новый словарь в локальную переменную, затем под `lock` подменить статическую ссылку и выставить `dbState`. `dbState` читать/писать тоже под `lock` (или сделать `volatile`, но `lock` надёжнее). Защиту от параллельного запуска (`if (dbState == Loading)`) сделать атомарной внутри того же `lock`.

Проверка: открыть приложение, многократно менять фильтр/«Скрыть сыгранные», параллельно перезаписать `SDBCache.bin`; протестировать архивирование при отсутствующем `SDBCache.bin` (временная копия контента) — без исключений.

---

### C5. Потеря настроек после миграции (сменился app identity)

- Файл: `LocoSwap/App.xaml.cs:45-57` (`Settings.Default.Upgrade()`), `78-88` (цикл запроса `TsPath`).
- Факт и пути — см. п. 1.2.

Что теряется: `TsPath`, `Language`, `FavoriteRoutes`, `ScenarioNameSuffix`, `CheckScenarioConsists`, `DoNotAutoArchiveWorkshopRoutes`, `Preset`.

Как исправить: одноразовый импорт из старого `user.config` **до** блока `Upgrade`/`while (TsPath == "")`.

```csharp
private static void MigrateLegacySettings()
{
    try
    {
        if (!string.IsNullOrEmpty(Settings.Default.TsPath)) return;   // у пользователя уже всё есть

        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocoSwap");
        if (!Directory.Exists(root)) return;

        var legacyPath = Directory.GetDirectories(root, "LocoSwap.exe_Url_*")
            .SelectMany(Directory.GetDirectories)
            .Select(dir => Path.Combine(dir, "user.config"))
            .Where(File.Exists)
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (legacyPath == null) return;

        var doc = XDocument.Load(legacyPath);
        string Get(string name)
        {
            var setting = doc.Descendants("setting")
                .FirstOrDefault(e => (string)e.Attribute("name") == name);
            return setting?.Element("value")?.Value;
        }

        if (!string.IsNullOrWhiteSpace(Get("TsPath"))) Settings.Default.TsPath = Get("TsPath");
        if (!string.IsNullOrWhiteSpace(Get("Language"))) Settings.Default.Language = Get("Language");
        if (!string.IsNullOrWhiteSpace(Get("ScenarioNameSuffix"))) Settings.Default.ScenarioNameSuffix = Get("ScenarioNameSuffix");
        if (bool.TryParse(Get("CheckScenarioConsists"), out var check)) Settings.Default.CheckScenarioConsists = check;
        if (bool.TryParse(Get("DoNotAutoArchiveWorkshopRoutes"), out var noArchive)) Settings.Default.DoNotAutoArchiveWorkshopRoutes = noArchive;

        // FavoriteRoutes хранится как <ArrayOfString><string>...</string></ArrayOfString>
        var favValue = Get("FavoriteRoutes");
        if (!string.IsNullOrWhiteSpace(favValue))
        {
            var favDoc = XDocument.Parse(favValue);
            var favs = new StringCollection();
            foreach (var s in favDoc.Descendants("string")) favs.Add(s.Value);
            Settings.Default.FavoriteRoutes = favs;
        }

        // Preset сериализован XmlSerializer'ом (SettingsSerializeAs.Xml)
        var presetValue = Get("Preset");
        if (!string.IsNullOrWhiteSpace(presetValue))
        {
            using var sr = new StringReader(presetValue);
            var serializer = new XmlSerializer(typeof(SwapPreset));
            Settings.Default.Preset = (SwapPreset)serializer.Deserialize(sr);
        }

        Settings.Default.Save();
        Log.Information("Settings migrated from {0}", legacyPath);
    }
    catch (Exception e)
    {
        Log.Warning(e, "Legacy settings migration failed");
    }
}
```

Требуются `using System.Collections.Specialized; using System.Xml.Linq; using System.Xml.Serialization; using System.IO;`.

Важные ограничения:
- импорт только при пустом `TsPath` (иначе затрём актуальные настройки);
- `Preset` десериализуется в `ObservableCollection` read-only свойство — проверено, что текущий формат читается (в `user.config` есть `<setting name="Preset" serializeAs="Xml">`);
- тестировать на копии реального старого `user.config` (не на живом профиле);
- возможен нюанс: в старом конфиге `Preset` может отсутствовать — тогда `Settings.Default.Preset` останется `null`, а дальше в `OnStartup` есть `if (Settings.Default.Preset == null) Settings.Default.Preset = new SwapPreset();` — ок, но лучше проверить порядок вызовов.

Ожидаемый эффект: после обновления пользователь не вводит путь к RailWorks заново и не теряет пресеты/избранное.

---

### C6. Пути от текущей рабочей директории (temp, лог, руководство)

- `LocoSwap/Utilities.cs:14-17` — `Directory.GetCurrentDirectory()\temp`.
- `LocoSwap/App.xaml.cs:38` — `WriteTo.File("debug.log")`.
- `LocoSwap/Utilities.cs:185` — руководство относительно cwd.
- Косвенно: `Utilities.GetSerzPath()` использует `Settings.TsPath` — это ок.

Последствия: запуск через ярлык/ассоциацию/из другой папки → файлы уходят в чужой каталог; в `C:\Program Files` или `System32` может не быть прав; логи «теряются», из-за чего баг выглядит «без ошибок» (см. 1.3).

Как исправить:

```csharp
public static string GetTempDir()
{
    var dir = Path.Combine(Path.GetTempPath(), "LocoSwap");
    Directory.CreateDirectory(dir);
    return dir;
}
```

Лог:

```csharp
var logDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocoSwap", "logs");
Directory.CreateDirectory(logDir);
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Debug()
    .WriteTo.Console()
    .WriteTo.File(Path.Combine(logDir, "debug.log"),
        rollingInterval: RollingInterval.Infinite,
        rollOnFileSizeLimit: false)
    .CreateLogger();
```

Руководство — от `AppContext.BaseDirectory` (см. C1).

Примечания:
- `TsSerializer.BinToXml` проверяет `binPath.StartsWith(Utilities.GetTempDir())` — с `%TEMP%\LocoSwap` логика сохраняется;
- очистка temp на старте (`App.xaml.cs:64-74`) тогда чистит только свою папку — это плюс;
- путь `%LOCALAPPDATA%` — предпочтительнее `AppContext.BaseDirectory` для логов (папка установки может быть read-only);
- после изменения путей старые `bin\...\temp` и `debug.log` можно удалить.

---

## 3. Средние — реальные баги, заметные после миграции

### M1. `TsSerializer`: возможный дедлок, нет проверки кода возврата, процесс не освобождается

- Файл: `LocoSwap/TsSerializer.cs:12-28` (`InvokeSerz`), `58-61` (`BinToXml`), `84-90` (`Save`).
- `WaitForExit()` вызывается до чтения перенаправленных потоков → при большом выводе возможен дедлок (сейчас `serz` пишет мало, но это мина).
- `Process` не `Dispose`, код возврата не проверяется; при ошибке `serz` ожидается несуществующий `.xml`.

Как исправить (простой вариант):

```csharp
using (Process serz = InvokeSerz(tempBinPath))
{
    string stdout = serz.StandardOutput.ReadToEnd();
    string stderr = serz.StandardError.ReadToEnd();
    serz.WaitForExit();
    if (serz.ExitCode != 0)
        throw new Exception($"serz failed ({serz.ExitCode}): {stderr}");
}
```

Для `Save` так же читать вывод **до** `WaitForExit` (или использовать асинхронное чтение `OutputDataReceived`/`BeginOutputReadLine`). Логировать `stderr` и `ExitCode`.

Проверка: сохранить сценарий; временно переименовать `serz.exe` → понятное сообщение, без подвисания.

---

### M2. `SaveScenario` показывает неверную причину ошибки

- Файл: `LocoSwap/ScenarioEditWindow.xaml.cs:516-549`.
- Любое исключение (нет `serz.exe`, битый XML, занятый файл, нет прав) → «нет доступа на запись».

Как исправить: логировать `ex.ToString()`, а в `MessageBox` показывать `ex.Message` (или отдельный текст + подробности в лог). Можно добавить `catch (Exception ex)` с `return` и передачей текста в окно.

---

### M3. `CleanTextReader.Read()` не возвращает EOF

- Файл: `LocoSwap/ScenarioDb.cs:143-182`, метод `Read()` (149-153).
- При EOF `base.Read()` = `-1`, а метод возвращает `' '` → признак конца никогда не приходит. Сейчас `XmlReader` читает через `Read(char[], ...)`, поэтому не висит (проверено экспериментально), но любой одиночный `Read()` зациклится.

Как исправить:

```csharp
public override int Read()
{
    var val = base.Read();
    if (val == -1) return -1;
    return XmlConvert.IsXmlChar((char)val) ? val : ' ';
}
```

Проверка: сценарий как в тесте — обычный XML и XML с невалидным символом читаются, завершение есть.

---

### M4. `async void` + `Dispatcher.Invoke` после закрытия окна

- Файл: `LocoSwap/ScenarioEditWindow.xaml.cs:132-173` (`ReadScenario`), `291-409` (`LookupVehicles`), `143/162/315/374` — `Dispatcher.Invoke`.
- Если закрыть окно во время сканирования/загрузки, `Dispatcher.Invoke` бросит `TaskCanceledException`/`InvalidOperationException` в `async void` → необработанное исключение (и, без C2, тихий выход).

Как исправить: проверять `IsLoaded`/`_isClosing`, оборачивать `Dispatcher.Invoke` в `try/catch (TaskCanceledException)`, отменять `ScanCancellationTokenSource` в `Closed`.

---

## 4. Гигиена перехода (не ломает, но стоит привести в порядок)

### H1. `App.config` — убрать мёртвые секции .NET Framework

- `LocoSwap/App.config:3-10` — `configSections` с `Version=4.0.0.0` (работает через shim) и `<startup supportedRuntime=".NETFramework,Version=v4.8">` (игнорируется).
- `LocoSwap/App.config:33-60` — `<assemblyBinding>`/`<bindingRedirect>` (игнорируются).

Действия:
- удалить `<startup>` и `<runtime><assemblyBinding>`;
- `userSettings` оставить (нужны для `Settings`);
- `configSections` можно оставить как есть (проверено — работает) или пересоздать настройки из VS;
- добавить явный `<PackageReference Include="System.Configuration.ConfigurationManager" Version="8.0.x" />` (сейчас тип приходит из shared framework неявно);
- проверить, что после чистки `Settings.Default` читает/пишет (запуск + сохранение настроек).

### H2. `packages.config` и папка `packages/` — мёртвый груз

- `LocoSwap/packages.config` — старый NuGet (DotNetZip, WindowsAPICodePack, Serilog 4.4 и т.п.); SDK-проект с `PackageReference` его не использует, `Microsoft.WindowsAPICodePack` в коде не встречается.
- Удалить `packages.config`, папку `packages/` в корне; проверить сборку.
- Старый лог `build.txt` содержит предупреждения `NU1903/NU1701` — к текущей сборке не относятся, можно удалить/обновить.

### H3. `app.manifest` — нет supportedOS и DPI

- `LocoSwap/app.manifest:24-58` — все `<supportedOS>` закомментированы, DPI-блок закомментирован.
- Итог: Windows включает режим совместимости (неверный `Environment.OSVersion`, нет Per-Monitor V2 DPI).

Добавить:

```xml
<compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
  <application>
    <supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" /> <!-- Windows 10/11 -->
  </application>
</compatibility>

<application xmlns="urn:schemas-microsoft-com:asm.v3">
  <windowsSettings>
    <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
    <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
  </windowsSettings>
</application>
```

Проверка: окно на мониторе с масштабом 150% остаётся чётким, размеры не «плывут».

### H4. Неиспользуемые `System.Drawing`-ресурсы

- `LocoSwap/VehicleAvailibility.cs:6` — `using System.Drawing;` не используется.
- `LocoSwap/Properties/Resources.resx` + `Resources.Designer.cs:63-101` — `Bitmap BulletGreen/BulletRed/BulletYellow`, `Icon icon_128`; в коде не читаются (статусы — PNG через pack-URI, см. `Converters/StatusToImageConverter.cs`).
- Действие: удалить ресурсы/`using` и пакет `System.Drawing.Common` из `LocoSwap.csproj:15` — меньше зависимостей (на Windows они и так работают, это чистка).
- Не забыть: `icon_128` может использоваться в `.csproj`/XAML как иконка приложения — проверить `LocoSwap.csproj:8` (`ApplicationIcon`) и XAML `Icon=`. Сейчас по XAML ссылок нет.

### H5. Публикация / деплой

- `LocoSwap.runtimeconfig.json` требует `Microsoft.WindowsDesktop.App 8.0` — у пользователей должен быть установлен .NET 8 Desktop Runtime.
- Публикационного профиля/скрипта нет; в репозитории `build.txt` — просто лог сборки.
- Рекомендуется:

```powershell
dotnet publish LocoSwap\LocoSwap.csproj -c Release -r win-x64 --self-contained true
```

Что **не** делать без тестов:
- `PublishTrimmed=true` — сломает WPF, `XmlSerializer`, `System.Configuration`, рефлексию;
- `PublishAot` — не поддерживается WPF;
- single-file — проверить настройки (`ConfigurationManager` и путь `user.config`) перед релизом; безопаснее начать с обычного self-contained.

### H6. Культуро-зависимые `ToLower()/ToUpper()`

- `LocoSwap/ScenarioEditWindow.xaml.cs:355, 839`; `Scenario.cs:49, 71`; `MainWindow`-фильтры используют `OrdinalIgnoreCase` (это ок).
- На турецкой локали `"I".ToLower()` = `"ı"` — может ломать сравнение путей/ключей ресурсов. Заменить на `ToLowerInvariant()`/`ToUpperInvariant()` (для ключей ресурсов — обязательно).

---

## 5. Что после миграции корректно (не трогать)

- `Microsoft.Win32.OpenFolderDialog` (`Utilities.cs:35`) — новый API .NET 8, заменяет старый FolderBrowserDialog.
- `System.Configuration` + `Settings` + XML-сериализация `SwapPreset` — работает (в `user.config` видно `serializeAs="Xml"`; лог запуска: `SwapPreset has 31 items`).
- Satellite-ресурсы (`de/fr/it/nl/ru` в output) — работают.
- `ZipFile`/`ZipArchive` для `.ap`, `XDocument`/`XPath`, `XmlSerializer` для `LocoSwap_ScenarioDb.xml` — работают.
- `System.Drawing.Common` на Windows — работает (нужен только для H4-ресурсов).
- Pack-URI картинок (`/LocoSwap;component/Resources/...`) — работают.
- `App.config` → `LocoSwap.dll.config` — копируется и читается.
- Debug/Release сборка без ошибок и предупреждений.

---

## 6. Рекомендуемый порядок исправлений (по коммитам)

Каждый пункт — отдельный коммит, чтобы легко откатывать.

- [x] **Шаг 1. C2** — диагностика: не удалять лог, `MessageBox` + `CloseAndFlush`, `OnExit`. Это фундамент: после него любые дальнейшие баги видны.
- [ ] **Шаг 2. C6** — перенести `temp` в `%TEMP%\LocoSwap`, лог в `%LOCALAPPDATA%\LocoSwap\logs`, руководство от `AppContext.BaseDirectory`. Проверить сохранение сценария (там используется `GetTempDir()` и `StartsWith` в `TsSerializer`).
- [ ] **Шаг 3. C1** — `OpenManual` через shell + ресурс сообщения.
- [ ] **Шаг 4. C3** — `FileSystemWatcher` в поле + `Dispose`.
- [ ] **Шаг 5. C4** — блокировки в `ScenarioDb`, копии словарей, null-safety.
- [ ] **Шаг 6. M1, M2, M3** — `serz` (чтение потоков/exit code/Dispose), понятные ошибки сохранения, EOF в `CleanTextReader`.
- [ ] **Шаг 7. M4** — отмена/защита `Dispatcher.Invoke` при закрытии окна.
- [ ] **Шаг 8. C5** — миграция настроек (только после ручного теста на копиях старых `user.config`).
- [ ] **Шаг 9. H1-H4, H6** — чистка конфига/пакетов/manifest/ресурсов/культуры.
- [ ] **Шаг 10. H5** — publish-скрипт, проверка на чистой машине/VM без SDK.

### Минимальный набор тестов после каждого шага

1. Запуск на чистом профиле (удалить/переименовать `%LOCALAPPDATA%\LocoSwap\LocoSwap_Url_*`): запрос пути к RailWorks, список маршрутов, открытие сценария.
2. Открыть папку сценария (обычного и из `.ap`).
3. Открыть руководство (с файлом и без).
4. Сохранить сценарий (в т.ч. из `.ap`) — появляются бэкапы, файлы читаются в TS.
5. Архивировать/разархивировать маршрут, в т.ч. без `SDBCache.bin`.
6. Во время открытого окна перезаписать `SDBCache.bin` — статусы обновляются, исключений нет.
7. Сменить язык, перезапустить — язык сохранился.
8. Проверить `debug.log` после намеренного исключения — есть стек.

---

## 7. Заготовка промпта для нового чата

> Проект `E:\Документы\GitHub\LocoSwap` (WPF, net8.0-windows), ветка `dev`.
> Прочитай `NET8_MIGRATION_AUDIT.md` в корне репозитория — это согласованный план после перехода с .NET Framework 4.8.
> Реализуй шаг N: [ID задачи, например C2]. Сделай отдельный коммит, не трогай остальные пункты.
> После правки: `dotnet build LocoSwap\LocoSwap.csproj` (0 ошибок), проверь сценарий из раздела «Проверка» этого пункта.
> Учти: в `MainWindow.xaml.cs` писать только `LocoSwap.Language.Resources.*` (иначе `XmlLanguage` и CS1061).

---

## 8. Открытые вопросы (решить перед соответствующим шагом)

1. **C1/папка `.ap`**: сейчас открывается папка, где лежит `.ap`. Может, лучше выделять сам архив в Проводнике (`explorer.exe /select,"<path>"`)? Решить перед доработкой.
2. **C2**: всегда завершать приложение при необработанном исключении или пытаться продолжить (`e.Handled = true` без `Shutdown`)? Продолжение может оставить приложение в невалидном состоянии; для утилиты, меняющей файлы, безопаснее завершение.
3. **C5**: миграцию делать автоматически при пустом `TsPath` или спрашивать пользователя («Найдены настройки предыдущей версии, импортировать?»)?
4. **C6**: лог в `%LOCALAPPDATA%` (рекомендуется) или рядом с exe (удобно для портативного использования)? Можно поддержать оба: если рядом с exe есть запись — писать туда, иначе в `%LOCALAPPDATA%`.
5. **H5**: целевой сценарий поставки — framework-dependent (маленький архив, нужен Runtime) или self-contained (большой, работает без установки)? От этого зависит `publish`.

---

## Приложение A. Диагностические команды

```powershell
# где лежат настройки
Get-ChildItem "$env:LOCALAPPDATA\LocoSwap" -Recurse -Filter user.config |
  ForEach-Object { "{0}`t{1}`t{2}" -f $_.Directory.Parent.Name, $_.Length, $_.LastWriteTime }

# сборка
dotnet build LocoSwap\LocoSwap.csproj -c Release -v q --nologo

# поиск оставшихся "опасных" API (должно быть пусто, кроме TsSerializer)
Select-String -Path LocoSwap\*.cs -Pattern "Process\.Start" |
  Where-Object { $_.Line -notmatch "UseShellExecute|explorer\.exe" }
```

## Приложение B. Ключевые факты для быстрой ориентации

- `Process.Start` без shell → `Win32Exception` (проверено на net8).
- Идентификатор настроек: `LocoSwap.exe_Url_*` (Framework) → `LocoSwap_Url_*` (.NET 8).
- `App.config` копируется как `LocoSwap.dll.config`; `System.Configuration.ConfigurationManager` есть в WindowsDesktop 8.
- Debug и Release собираются чисто; `bin\Release\net8.0-windows` содержит `temp` и `debug.log` — признак запуска с cwd = папка сборки.
- Реальный `debug.log` (08.12.26 23:44) заканчивается на «SDB is read» — падение в тот запуск не логировалось (перекликается с C2/C6).
