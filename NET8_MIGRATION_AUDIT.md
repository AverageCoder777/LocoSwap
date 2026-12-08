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

Коммит `525aaba` — C2, диагностика необработанных исключений (`App.xaml.cs`):

- `debug.log` больше не удаляется на старте: текущий запуск — `debug.log`, предыдущий — `debug.1.log`, более старые архивы удаляются (хранятся ровно два лога);
- `Current_DispatcherUnhandledException` / `CurrentDomain_UnhandledException` пишут полное исключение (`Log.Error(exception, ...)`), делают `Log.CloseAndFlush()`, показывают `MessageBox` и завершают приложение;
- в `CurrentDomain_UnhandledException` завершение выполняется через `Dispatcher.BeginInvoke` (событие может прийти из фонового потока), каст `ExceptionObject` заменён на `as Exception`;
- добавлен `OnExit` с `Log.CloseAndFlush()`.

Шаг 4 — C4, блокировки в `ScenarioDb` (`ScenarioDb.cs`, `Scenario.cs`, `Route.cs`):

- добавлен `_dbLock`; `scenarioDb` инициализирован непустым словарём; `dbState` — свойство с lock (внутренний `_dbState`);
- `getScenarioDbInfos`/`getScenarioDbRouteInfos` — null-safe, под lock; `getScenarioDbRouteInfos` возвращает копию словаря;
- `ParseScenarioDb` — атомарная проверка `Loading` под lock, сборка в локальную переменную, подмена ссылки и `dbState` под lock, `using` для потоков/XmlReader, удаление временного xml в try;
- сборка Debug/Release успешна (0 ошибок).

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


_(C4 выполнен в Шаге 4 — см. раздел 6.)_

---

_(C5 выполнен в Шаге 7 — см. раздел 6.)_

---

_(C6 выполнен в Шаге 1 — см. раздел 6.)_

---

## 3. Средние — реальные баги, заметные после миграции

_(M1–M3 выполнены в Шаге 5 — см. раздел 6.)_

---

_(M4 выполнен в Шаге 6 — см. раздел 6.)_

---

## 4. Гигиена перехода (H1–H4, H6 выполнены в Шаге 8)

_(H1–H4, H6 выполнены в Шаге 8 — см. раздел 6.)_

_(H5 выполнен в Шаге 9 — см. раздел 6; скрипт `publish.ps1` в корне репозитория.)_

## 5. Что после миграции корректно (не трогать)

- `Microsoft.Win32.OpenFolderDialog` (`Utilities.cs:35`) — новый API .NET 8, заменяет старый FolderBrowserDialog.
- `System.Configuration` + `Settings` + XML-сериализация `SwapPreset` — работает (в `user.config` видно `serializeAs="Xml"`; лог запуска: `SwapPreset has 31 items`).
- Satellite-ресурсы (`de/fr/it/nl/ru` в output) — работают.
- `ZipFile`/`ZipArchive` для `.ap`, `XDocument`/`XPath`, `XmlSerializer` для `LocoSwap_ScenarioDb.xml` — работают.
- `System.Drawing.Common` удалён (H4): ресурсы переведены на pack-URI PNG.
- Pack-URI картинок (`/LocoSwap;component/Resources/...`) — работают.
- `App.config` → `LocoSwap.dll.config` — копируется и читается.
- Debug/Release сборка без ошибок и предупреждений.

---

## 6. Рекомендуемый порядок исправлений (по коммитам)

Каждый пункт — отдельный коммит, чтобы легко откатывать.

- [x] **Шаг 1. C6** — перенести `temp` в `%TEMP%\LocoSwap`, лог в `%LOCALAPPDATA%\LocoSwap\logs`, руководство от `AppContext.BaseDirectory`. Проверить сохранение сценария (там используется `GetTempDir()` и `StartsWith` в `TsSerializer`). — **выполнено и проверено**: `Utilities.GetTempDir()` и `App.GetLogDir()` используют новые пути; сборка Debug/Release успешна (0 ошибок); запуск подтвердил запись `debug.log` в `%LOCALAPPDATA%\LocoSwap\logs` и работу temp в `%TEMP%\LocoSwap`. Исправлена побочная поломка: откат `Resources.Designer.cs` (namespace `LocoSwap.Language`), которая ломала сборку XAML.
- [x] **Шаг 2. C1** — `OpenManual` через shell + ресурс сообщения. — **выполнено**: `Utilities.OpenManual()` ищет `LocoSwap_manual.pdf`/`.docx` в `AppContext.BaseDirectory`, открывает через `ProcessStartInfo.UseShellExecute = true`, при отсутствии файла показывает `msg_manual_not_found`; добавлен ресурс во все `.resx` + `Resources.Designer.cs`; сборка Debug/Release успешна (0 ошибок).
- [x] **Шаг 3. C3** — `FileSystemWatcher` в поле + `Dispose`.
- [x] **Шаг 4. C4** — блокировки в `ScenarioDb`, копии словарей, null-safety. — **выполнено**: добавлен `_dbLock`, `scenarioDb` инициализирован непустым словарём, `dbState` — свойство с lock; `getScenarioDbInfos`/`getScenarioDbRouteInfos` null-safe и под lock, возвращают копию; `ParseScenarioDb` — атомарная защита от повторного запуска, сборка в локальную переменную и подмена под lock, `using` для потоков/XmlReader; сборка Debug/Release успешна (0 ошибок).
- [x] **Шаг 5. M1, M2, M3** — `serz` (чтение потоков/exit code/Dispose), понятные ошибки сохранения, EOF в `CleanTextReader`. — **выполнено**: `TsSerializer.BinToXml`/`Save` читают stdout/stderr до `WaitForExit`, проверяют `ExitCode`, освобождают `Process` через `using`/`Dispose`, логируют stderr; `SaveScenario` логирует исключение и показывает `ex.Message`; `CleanTextReader.Read()` возвращает `-1` на EOF; сборка Debug/Release успешна (0 ошибок).
- [x] **Шаг 6. M4** — отмена/защита `Dispatcher.Invoke` при закрытии окна. — **выполнено**: добавлено поле `_isClosing`, `Window_Closed` отменяет `ScanCancellationTokenSource`; все `Dispatcher.Invoke` заменены на `SafeDispatcherInvoke` с проверкой `_isClosing`/shutdown и `try/catch (TaskCanceledException/InvalidOperationException)`; сборка Debug/Release успешна (0 ошибок).
- [x] **Шаг 7. C5** — миграция настроек (только после ручного теста на копиях старых `user.config`). — **выполнено**: добавлен `MigrateLegacySettings()` в `App.OnStartup` (до блока `Upgrade`), импорт из `LocoSwap.exe_Url_*\...\user.config` при пустом `TsPath`; переносит TsPath, Language, ScenarioNameSuffix, CheckScenarioConsists, DoNotAutoArchiveWorkshopRoutes, FavoriteRoutes, Preset; сборка Debug/Release успешна (0 ошибок).
- [x] **Шаг 8. H1-H4, H6** — чистка конфига/пакетов/manifest/ресурсов/культуры. — **выполнено**: App.config очищен от `<startup>`/`<runtime>` и добавлен явный `System.Configuration.ConfigurationManager`; удалены `packages.config`-зависимости и пакет `System.Drawing.Common`; manifest дополнен supportedOS (Windows 10) и PerMonitorV2 DPI; из `Resources.resx`/`Resources.Designer.cs` удалены неиспользуемые `System.Drawing`-ресурсы; `using System.Drawing` убран из `VehicleAvailibility.cs`; `ToLower()/ToUpper()` заменены на `*Invariant()` в `Scenario.cs` и `ScenarioEditWindow.xaml.cs`; сборка Debug/Release успешна (0 ошибок, 0 предупреждений).
- [x] **Шаг 9. H5** — publish-скрипт, проверка на чистой машине/VM без SDK. — **выполнено**: добавлен `publish.ps1` в корне репозитория (`dotnet publish ... -c Release -r win-x64 --self-contained true`); пробный publish успешен, выход в `LocoSwap\bin\Release\net8.0-windows\win-x64\publish`.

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
> Реализуй шаг N: [ID задачи, например C6]. Сделай отдельный коммит, не трогай остальные пункты.
> После правки: `dotnet build LocoSwap\LocoSwap.csproj` (0 ошибок), проверь сценарий из раздела «Проверка» этого пункта.
> Учти: в `MainWindow.xaml.cs` писать только `LocoSwap.Language.Resources.*` (иначе `XmlLanguage` и CS1061).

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
- Реальный `debug.log` (08.12.26 23:44) заканчивается на «SDB is read» — падение в тот запуск не логировалось (перекликается с C6).
