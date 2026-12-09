using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;
using System.Xml.Serialization;
using LocoSwap.Properties;
using Serilog;

namespace LocoSwap;
    public partial class App : Application
    {
        private const string LogFileName = "debug.log";
        private const string PreviousLogFileName = "debug.1.log";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            ArchivePreviousLog();

            string logDir = GetLogDir();

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.Console()
                .WriteTo.File(Path.Combine(logDir, LogFileName),
                    rollingInterval: RollingInterval.Infinite,
                    rollOnFileSizeLimit: false)
                .CreateLogger();

            Log.Debug("LocoSwap version {0} starting up..", Assembly.GetEntryAssembly().GetName().Version.ToString());

            MigrateLegacySettings();

            if (Settings.Default.UpgradeRequired)
            {
                Log.Debug("Upgrade detected, migrating settings..");
                try
                {
                    Settings.Default.Upgrade();
                    Settings.Default.UpgradeRequired = false;
                }
                catch (Exception)
                {
                    Log.Debug("Could not migrate settings!");
                }
            }

            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
            Current.DispatcherUnhandledException += Current_DispatcherUnhandledException;

            SetLanguageDictionary();

            // Apply saved theme
            switch (Settings.Default.Theme)
            {
                case "Light":
                    Current.ThemeMode = System.Windows.ThemeMode.Light;
                    break;
                case "Dark":
                    Current.ThemeMode = System.Windows.ThemeMode.Dark;
                    break;
                default:
                    Current.ThemeMode = System.Windows.ThemeMode.System;
                    break;
            }

            foreach (string file in Directory.GetFiles(Utilities.GetTempDir()))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            if (Settings.Default.Preset is null) Settings.Default.Preset = new SwapPreset();

            while (Settings.Default.TsPath == "")
            {
                MessageBox.Show(Language.Resources.msg_first_time, Language.Resources.msg_message, MessageBoxButton.OK, MessageBoxImage.Information);
                var selected = Utilities.ChangeTsPath();
                if (!selected)
                {
                    MessageBox.Show(Language.Resources.msg_ts_path_required, Language.Resources.msg_message, MessageBoxButton.OK, MessageBoxImage.Information);
                    Current.Shutdown();
                    return;
                }
            }

            Log.Debug("SwapPreset has {0} items", Settings.Default.Preset.List.Count);

            FrameworkElement.LanguageProperty.OverrideMetadata(
              typeof(FrameworkElement),
              new FrameworkPropertyMetadata(
                  XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)
                  )
              );

            string[] args = Environment.GetCommandLineArgs();
            string scenarioPath = null;
            int? consistIndex = null;
            int? vehicleIndex = null;
            int i = 1;
            while (i < args.Length)
            {
                if (args[i] == "--edit-only")
                {
                    i++;
                    continue;
                }
                if (args[i] == "--consist" && i + 1 < args.Length)
                {
                    int.TryParse(args[i + 1], out int ci);
                    consistIndex = ci;
                    i += 2;
                    continue;
                }
                if (args[i] == "--vehicle" && i + 1 < args.Length)
                {
                    int.TryParse(args[i + 1], out int vi);
                    vehicleIndex = vi;
                    i += 2;
                    continue;
                }
                scenarioPath ??= args[i];
                i++;
            }

            string routeId = null;
            string scenarioId = null;
            if (scenarioPath is not null && Directory.Exists(scenarioPath))
            {
                var scenarioDir = new DirectoryInfo(scenarioPath);
                scenarioId = scenarioDir.Name;
                var routeDir = scenarioDir.Parent is not null ? scenarioDir.Parent.Parent : null;
                routeId = routeDir is not null ? routeDir.Name : null;
            }
            else if (args.Length >= 2)
            {
                routeId = args[1];
                if (args.Length >= 3) scenarioId = args[2];
            }

            try
            {
                if (routeId is not null && scenarioId is not null)
                {
                    var scenario = new Scenario(new Route(routeId), scenarioId, "");
                    var w = new ScenarioEditWindow(routeId, scenario);
                    w.Show();
                    if (consistIndex.HasValue && vehicleIndex.HasValue)
                    {
                        w.SelectConsistAndVehicle(consistIndex.Value, vehicleIndex.Value);
                    }
                }
                else
                {
                    var mainWindow = new MainWindow(routeId, scenarioId, consistIndex, vehicleIndex);
                    mainWindow.Show();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Не удалось открыть сценарий: " + ex.Message, "LocoSwap", MessageBoxButton.OK, MessageBoxImage.Error);
                new MainWindow().Show();
            }
        }
        private static void MigrateLegacySettings()
        {
            try
            {
                if (!string.IsNullOrEmpty(Settings.Default.TsPath)) return;

                var root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocoSwap");
                if (!Directory.Exists(root)) return;

                var legacyPath = Directory.GetDirectories(root, "LocoSwap.exe_Url_*")
                    .SelectMany(Directory.GetDirectories)
                    .Select(dir => Path.Combine(dir, "user.config"))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                if (legacyPath is null) return;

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

                var favValue = Get("FavoriteRoutes");
                if (!string.IsNullOrWhiteSpace(favValue))
                {
                    var favDoc = XDocument.Parse(favValue);
                    var favs = new StringCollection();
                    foreach (var s in favDoc.Descendants("string")) favs.Add(s.Value);
                    Settings.Default.FavoriteRoutes = favs;
                }

                var presetValue = Get("Preset");
                if (!string.IsNullOrWhiteSpace(presetValue))
                {
                    using var sr = new StringReader(presetValue);
                    var serializer = new XmlSerializer(typeof(SwapPreset));
                    Settings.Default.Preset = (SwapPreset)serializer.Deserialize(sr);
                }

                Settings.Default.UpgradeRequired = false;
                Settings.Default.Save();
                Log.Information("Settings migrated from {0}", legacyPath);
            }
            catch (Exception e)
            {
                Log.Warning(e, "Legacy settings migration failed");
            }
        }

        private static string GetLogDir()
        {
            string logDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LocoSwap", "logs");
            Directory.CreateDirectory(logDir);
            return logDir;
        }
        private static void ArchivePreviousLog()
        {
            try
            {
                string logDir = GetLogDir();
                string logFile = Path.Combine(logDir, LogFileName);
                string previousLogFile = Path.Combine(logDir, PreviousLogFileName);

                foreach (string file in Directory.GetFiles(logDir, "debug.*.log"))
                {
                    if (!string.Equals(Path.GetFileName(file), PreviousLogFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(file);
                    }
                }

                if (File.Exists(logFile))
                {
                    File.Move(logFile, previousLogFile, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                Debug.Print("Can not archive existing log file: " + ex.Message);
            }
        }

        private void Current_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;

            ReportUnhandledException(e.Exception, "UI");

            try
            {
                Current.Shutdown();
            }
            catch (Exception ex)
            {
                Debug.Print("Can not shut down after unhandled exception: " + ex.Message);
            }
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            ReportUnhandledException(e.ExceptionObject as Exception, "AppDomain");
            try
            {
                Current?.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        Current.Shutdown();
                    }
                    catch (Exception ex)
                    {
                        Debug.Print("Can not shut down after unhandled exception: " + ex.Message);
                    }
                }));
            }
            catch (Exception ex)
            {
                Debug.Print("Can not dispatch shutdown: " + ex.Message);
            }
        }

        private static void ReportUnhandledException(Exception exception, string source)
        {
            try
            {
                if (exception is not null)
                {
                    Log.Error(exception, "Uncaught {Source} exception", source);
                }
                else
                {
                    Log.Error("Uncaught {Source} exception (unknown exception object)", source);
                }
                Log.CloseAndFlush();
            }
            catch (Exception logException)
            {
                Debug.Print("Can not write unhandled exception to log: " + logException.Message);
            }

            try
            {
                MessageBox.Show(
                    (exception?.GetType().Name ?? "Error") + ": " +
                    (exception?.Message ?? "Unknown error") + Environment.NewLine +
                    Environment.NewLine + "Подробности в " + Path.Combine(GetLogDir(), LogFileName),
                    "LocoSwap", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception)
            { }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Log.CloseAndFlush();
            base.OnExit(e);
        }

        public static void SetLanguageDictionary()
        {
            var lang = Settings.Default.Language;
            if (lang == "") lang = Thread.CurrentThread.CurrentCulture.TwoLetterISOLanguageName;
            Log.Debug("Set language to {0}", lang);
            Language.Resources.Culture = lang switch
            {
                "de" => new CultureInfo("de-DE"),
                "fr" => new CultureInfo("fr-FR"),
                "it" => new CultureInfo("it-IT"),
                "nl" => new CultureInfo("nl-NL"),
                "ru" => new CultureInfo("ru-RU"),
                _ => new CultureInfo("en-US"),
            };
        }
    }
