# LocoSwap — аудит на соответствие лучшим практикам .NET 8

> Документ заменяет предыдущий `NET8_MIGRATION_AUDIT.md`. Старый контент удалён.

## 0. Метаданные

| Параметр | Значение |
|---|---|
| Проект | `LocoSwap` (WPF) |
| TFM | `net8.0-windows` (`LocoSwap/LocoSwap.csproj`) |
| SDK для сборки | 10.0.404 (проект собирается без ошибок) |
| Сборка | `dotnet build LocoSwap\LocoSwap.csproj` — Debug и Release: 0 ошибок, 0 предупреждений |
| Пакеты | Уязвимых/устаревших нет; `System.Configuration.ConfigurationManager` можно обновить 8.0.0 → 11.0.1 (не обязательно) |

## 1. Что уже соответствует .NET 8

- `Process.Start` для папок/файлов выполняется с `UseShellExecute = true`.
- Настройки: миграция из старых `LocoSwap.exe_Url_*\user.config`, `Upgrade()`, `UpgradeRequired`.
- Пути: логи в `%LOCALAPPDATA%\LocoSwap\logs`, temp в `%TEMP%\LocoSwap`, базовая директория через `AppContext.BaseDirectory`.
- `Microsoft.Win32.OpenFolderDialog` вместо устаревшего `FolderBrowserDialog`.
- Satellite-ресурсы `de/fr/it/nl/ru` работают.
- `ZipFile`/`ZipArchive`, `XDocument`/`XPath`, `XmlSerializer` для `LocoSwap_ScenarioDb.xml` работают.
- `System.Drawing.Common` удалён, ресурсы переведены на pack-URI PNG.
- `App.config` копируется как `LocoSwap.dll.config` и читается.
- `debug.log` сохраняет текущий и предыдущий запуск; необработанные исключения логируются с полным стеком.
- `ScenarioDb` защищён `_dbLock`, словари null-safe, возвращаются копии.
- `Serilog` используется для логирования, включая ошибки `serz`.

## 2. P0 — критично: корректность и безопасность

1. **Zip-slip в обработке `.ap`** (`Scenario.cs`, `ReadScenario`/`Save`): пути из `ZipArchiveEntry.FullName` не проверяются на выход за пределы целевого каталога. Добавить проверку `Path.GetFullPath` и отказ при выходе за пределы.
2. **Утечки ресурсов на путях исключений** (`Scenario.Save`): `FileStream` закрывается вручную; обернуть в `using`. То же для потоков `scenarioPropertiesFile.Open()` в `Scenario.Load`.
3. **Безопасность `Dispatcher` в `MainWindow`**: прямой `Application.Current.Dispatcher.Invoke(...)` без проверки закрытия окна. Добавить `SafeDispatcherInvoke` и отмену при закрытии (как в `ScenarioEditWindow`).
4. **`async void` обработчики** (`ReadScenarioDb`, `ReadScenario`, `SaveScenario`): исключения могут остаться необработанными. Обернуть тела в `try/catch`, логировать, не обновлять UI после закрытия.
5. **Риск дедлока процесса** (`TsSerializer`): чтение stdout/stderr и `WaitForExit()`. Использовать асинхронное чтение потоков и `WaitForExitAsync()`; гарантированно освобождать `Process`.

## 3. P1 — гигиена проекта

6. **Nullable и implicit usings отключены** (`LocoSwap.csproj`, `LocoSwap.Language.csproj`). Включать поэтапно (`<Nullable>enable</Nullable>`, `<ImplicitUsings>enable</ImplicitUsings>`), чтобы ловить null-ошибки.
7. **Нет анализаторов и `.editorconfig`**. Добавить `Microsoft.CodeAnalysis.NetAnalyzers`, `AnalysisLevel=latest`, `EnforceCodeStyleInBuild=true`. `dotnet format --verify-no-changes` сейчас сообщает ошибки форматирования пробелов.
8. **Устаревшая папка `packages/`** от эпохи `packages.config` остаётся в репозитории. Удалить и добавить в `.gitignore`; SDK-style восстановление использует глобальный кэш.
9. **Версии секций в `App.config`** остались `4.0.0.0`; обновить до `8.0.0.0` или убрать избыточную ссылку на `System.Configuration.ConfigurationManager`, если она уже есть в shared framework WPF.
10. **Нет тестов и CI**. Добавить тестовый проект для чистой логики (`Utilities.DetermineDisplayName`, `ScenarioDb.parseCompletion`, вспомогательные методы) и workflow сборки/публикации в GitHub Actions.

## 4. P2 — архитектура и модернизация

11. **Статическое изменяемое состояние** (`ScenarioDb`, `Settings`) и тяжёлый code-behind WPF ограничивают тестируемость. Для новых функций предпочитать сервисы + MVVM (`CommunityToolkit.Mvvm`) вместо добавления нового статического состояния.
12. **Создание `new Random()`** заменить на `Random.Shared` (.NET 6+).
13. **Форматирование даты** (`Scenario.Save`, timestamp) использовать с `CultureInfo.InvariantCulture`.
14. **Пустые блоки `catch`** (удаление временного XML в `ScenarioDb`) должны логировать ошибку.
15. **README** минимален; добавить инструкции по сборке, запуску и публикации.

## 5. Рекомендуемый порядок работ

1. Исправить P0: zip-slip, освобождение ресурсов, безопасность `Dispatcher`, обработка исключений в `async void`, асинхронный `serz`.
2. Запустить `dotnet format`, добавить `.editorconfig` и анализаторы; сборка с `/p:TreatWarningsAsErrors=true`.
3. Добавить тесты и CI.
4. Постепенно включать nullable и переносить логику из code-behind в сервисы/MVVM.

## 6. Проверочные команды

```powershell
dotnet build LocoSwap\LocoSwap.csproj -c Release
dotnet format --verify-no-changes
dotnet list LocoSwap\LocoSwap.csproj package --vulnerable --include-transitive
dotnet list LocoSwap\LocoSwap.csproj package --outdated
```
