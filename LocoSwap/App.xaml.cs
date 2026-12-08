using LocoSwap.Properties;
using Serilog;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Threading;

namespace LocoSwap
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private const string LogFileName = "debug.log";
        private const string PreviousLogFileName = "debug.1.log";

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            ArchivePreviousLog();

            Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.Console()
                .WriteTo.File(LogFileName,
                    rollingInterval: RollingInterval.Infinite,
                    rollOnFileSizeLimit: false)
                .CreateLogger();

            Log.Debug("LocoSwap version {0} starting up..", Assembly.GetEntryAssembly().GetName().Version.ToString());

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
            Application.Current.DispatcherUnhandledException += Current_DispatcherUnhandledException;

            SetLanguageDictionary();

            if (!Directory.Exists(Utilities.GetTempDir()))
            {
                Directory.CreateDirectory(Utilities.GetTempDir());
            }

            string[] files = Directory.GetFiles(Utilities.GetTempDir());
            foreach (string file in files)
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }

            if (Settings.Default.Preset == null) Settings.Default.Preset = new SwapPreset();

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

            // Set localisation properly (to display WPF dates in the local format)
            FrameworkElement.LanguageProperty.OverrideMetadata(
              typeof(FrameworkElement),
              new FrameworkPropertyMetadata(
                  XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)
                  )
              );

            string[] args = Environment.GetCommandLineArgs();
            // args[0] is exe path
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
                if (scenarioPath == null)
                {
                    scenarioPath = args[i];
                }
                i++;
            }

            string routeId = null;
            string scenarioId = null;
            if (scenarioPath != null && Directory.Exists(scenarioPath))
            {
                var scenarioDir = new DirectoryInfo(scenarioPath);
                scenarioId = scenarioDir.Name;
                var routeDir = scenarioDir.Parent != null ? scenarioDir.Parent.Parent : null;
                routeId = routeDir != null ? routeDir.Name : null;
            }
            else if (args.Length >= 2)
            {
                // пара routeid/scenarioid
                routeId = args[1];
                if (args.Length >= 3) scenarioId = args[2];
            }

            try
            {
                if (routeId != null && scenarioId != null)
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

        /// <summary>
        /// Храним только два лога: debug.log — текущий запуск и debug.1.log — предыдущий.
        /// Всё более старое удаляем, чтобы папка не засорялась.
        /// </summary>
        private static void ArchivePreviousLog()
        {
            try
            {
                string currentDir = Directory.GetCurrentDirectory();

                foreach (string file in Directory.GetFiles(currentDir, "debug.*.log"))
                {
                    if (!string.Equals(Path.GetFileName(file), PreviousLogFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Delete(file);
                    }
                }

                if (File.Exists(LogFileName))
                {
                    File.Move(LogFileName, PreviousLogFileName, overwrite: true);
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

            // Событие может прийти из фонового потока — завершение выполняем в UI-потоке.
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

        /// <summary>
        /// Записывает полное исключение в лог, сбрасывает лог на диск и показывает
        /// пользователю сообщение. Логирование и MessageBox не должны «съедать»
        /// исходную ошибку, поэтому каждый шаг обёрнут в try/catch.
        /// </summary>
        private static void ReportUnhandledException(Exception exception, string source)
        {
            try
            {
                if (exception != null)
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
                    Environment.NewLine + "Подробности в debug.log",
                    "LocoSwap", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception)
            {
                // MessageBox может сам бросить исключение, например при завершении приложения.
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Log.CloseAndFlush();
            base.OnExit(e);
        }

        public void SetLanguageDictionary()
        {
            var lang = Settings.Default.Language;
            if (lang == "") lang = Thread.CurrentThread.CurrentCulture.TwoLetterISOLanguageName;
            Log.Debug("Set language to {0}", lang);
            switch (lang)
            {
                case "de":
                    Language.Resources.Culture = new System.Globalization.CultureInfo("de-DE");
                    break;
                case "fr":
                    Language.Resources.Culture = new System.Globalization.CultureInfo("fr-FR");
                    break;
                case "it":
                    Language.Resources.Culture = new System.Globalization.CultureInfo("it-IT");
                    break;
                case "nl":
                    Language.Resources.Culture = new System.Globalization.CultureInfo("nl-NL");
                    break;
                case "ru":
                    Language.Resources.Culture = new System.Globalization.CultureInfo("ru-RU");
                    break;
                case "en":
                default:
                    Language.Resources.Culture = new System.Globalization.CultureInfo("en-US");
                    break;
            }
        }
    }
}
