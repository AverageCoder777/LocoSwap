using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LocoSwap.Properties;
using Serilog;

namespace LocoSwap;

public partial class MainWindow : Window, IDisposable
{
    private bool _isClosing;
    private GridViewColumn _routeSortColumn = null!;
    private ListSortDirection? _routeSortDirection;
    private GridViewColumn _scenarioSortColumn = null!;
    private ListSortDirection? _scenarioSortDirection;
    private readonly FileSystemWatcher _watcher;
    public ObservableCollection<Route> Routes { get; } = [];
    public ObservableCollection<Scenario> Scenarios { get; } = [];
    public string WindowTitle { get; set; } = "LocoSwap";
    private bool _disposed;
    public MainWindow(string? routeId = null, string? scenarioId = null, int? consistIndex = null, int? vehicleIndex = null)
    {
        InitializeComponent();
        _isClosing = false;
        Closing += (s, e) => _isClosing = true;
        UpdateColumnVisibility();

        DataContext = this;
        WindowTitle = "LocoSwap " + Assembly.GetEntryAssembly()!.GetName().Version!.ToString();

        var routes = Route.ListAllRoutes();

        foreach (Route route in routes)
        {
            try
            {
                route.PropertyChanged += Route_PropertyChanged;
                Routes.Add(route);
            }
            catch (Exception)
            {
            }
        }
        ReadScenarioDb();

        _watcher = new FileSystemWatcher(Path.Combine(Settings.Default.TsPath, "Content"))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite
        };

        _watcher.Changed += OnSDBCacheUpdate;
        _watcher.Created += OnSDBCacheUpdate;

        _watcher.Filter = "SDBCache.bin";
        _watcher.IncludeSubdirectories = false;
        _watcher.EnableRaisingEvents = true;

        Loaded += On_MainWindow_Loaded;

        if (routeId is not null)
        {
            var selectedRoute = Routes.FirstOrDefault(r => r.Id == routeId);
            if (selectedRoute is not null)
            {
                Loaded += (s, e) =>
                {
                    RouteList.SelectedItem = selectedRoute;
                    if (scenarioId is not null)
                    {
                        var scenario = Scenarios.FirstOrDefault(sc => sc.Id == scenarioId);
                        if (scenario is not null)
                        {
                            ScenarioList.SelectedItem = scenario;
                            if (consistIndex.HasValue && vehicleIndex.HasValue)
                            {
                                var w = new ScenarioEditWindow(routeId, scenario);
                                w.Show();
                                w.SelectConsistAndVehicle(consistIndex.Value, vehicleIndex.Value);
                            }
                            else
                            {
                                new ScenarioEditWindow(routeId, scenario).Show();
                            }
                        }
                    }
                };
            }
        }
        Closed += On_MainWindow_Closed;
    }

    private void On_MainWindow_Closed(object? sender, EventArgs e)
    {
        _isClosing = true;
        Dispose();
    }
    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed) return;

        if (disposing)
        {
            if (_watcher is not null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Changed -= OnSDBCacheUpdate;
                _watcher.Created -= OnSDBCacheUpdate;
                _watcher.Dispose();
            }
        }

        _disposed = true;
    }
    private void On_MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        if (CollectionViewSource.GetDefaultView(RouteList.ItemsSource) is CollectionView routeListView)
        {
            routeListView.Filter = RouteFilter;
        }

        if (CollectionViewSource.GetDefaultView(ScenarioList.ItemsSource) is CollectionView scenarioListView)
        {
            scenarioListView.Filter = ScenarioFilter;
        }
    }

    private void GridViewColumnHeader_Click(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader header) return;
        var column = header.Column;
        if (column is null) return;

        if (sender is not ListView listView) return;

        string? propertyName = null;
        if (column.DisplayMemberBinding is Binding binding)
        {
            propertyName = binding.Path?.Path;
        }
        else
        {
            if (listView == RouteList) propertyName = "IsFavorite";
            else if (listView == ScenarioList) propertyName = "ScenarioVehiclesExist";
        }

        if (string.IsNullOrEmpty(propertyName)) return;

        CollectionView view = (CollectionView)CollectionViewSource.GetDefaultView(listView.ItemsSource);
        if (view is null) return;

        bool isRoute = listView == RouteList;
        ref GridViewColumn currentColumn = ref (isRoute ? ref _routeSortColumn : ref _scenarioSortColumn);
        ref ListSortDirection? currentDirection = ref (isRoute ? ref _routeSortDirection : ref _scenarioSortDirection);

        if (currentColumn != column)
        {
            currentColumn = column;
            currentDirection = ListSortDirection.Ascending;
        }
        else
        {
            currentDirection = currentDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;
        }

        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new SortDescription(propertyName, currentDirection.Value));
    }

    private void Route_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == "IsFavorite")
        {
            Route? route = sender as Route;
            if (route is null) return;
            StringCollection favorite = Settings.Default.FavoriteRoutes ?? [];
            if (Settings.Default.FavoriteRoutes is null) Settings.Default.FavoriteRoutes = favorite;
            if (route.IsFavorite)
            {
                Log.Debug("Adding {0} to favorite..", route.Name);
                favorite.Add(route.Id);
            }
            else
            {
                Log.Debug("Removing {0} from favorite..", route.Name);
                favorite.Remove(route.Id);
            }
            Settings.Default.Save();
        }
    }

    private void RouteList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RouteList.SelectedItem is not null)
        {
            Refresh_Scenario_List();
        }
        else
        {
            Scenarios.Clear();
        }
    }

    private void Refresh_Scenario_List()
    {
        Scenarios.Clear();
        Route route = (Route)RouteList.SelectedItem;

        string routeDirectory = Route.GetRouteDirectory(route.Id);
        string scenariosDirectory = Scenario.GetScenariosDirectory(route.Id);

        if (Directory.Exists(scenariosDirectory))
        {
            string[] scenarioDirectories = Directory.GetDirectories(scenariosDirectory);
            foreach (string directory in scenarioDirectories)
            {
                string id = new DirectoryInfo(directory).Name;
                string xmlPath = Path.Combine(directory, "ScenarioProperties.xml");
                string xmlPathIfArchived = Path.Combine(directory, "ScenarioPropertiesLocoSwapOff.xml");
                string binPath = Path.Combine(directory, "Scenario.bin");
                if (!File.Exists(binPath) || (!File.Exists(xmlPath) && !File.Exists(xmlPathIfArchived))) continue;
                Scenarios.Add(new Scenario(route, id, ""));
            }
        }
        string[] allowedExtensions = [".ap", ".ap.LSoff"];
        string[] apFiles = Directory.GetFiles(routeDirectory, "*", SearchOption.TopDirectoryOnly).Where(file => allowedExtensions.Any(file.EndsWith)).ToArray();
        foreach (string apPath in apFiles)
        {
            try
            {
                using ZipArchive zipFile = ZipFile.OpenRead(apPath);
                try
                {
                    Regex scenarioPropFileRegex = RegexHelpers.ScenarioPropFileRegex();
                    foreach (ZipArchiveEntry file in zipFile.Entries)
                    {
                        Match match = scenarioPropFileRegex.Match(file.FullName);
                        if (match.Success &&
                            zipFile.Entries.Any(file2 => file2.FullName == match.Groups[1].Value + "Scenario.bin") &&
                            !File.Exists(Path.Combine(routeDirectory, "Scenarios", match.Groups[2].Value, "ScenarioProperties.xml")))
                        {
                            Scenarios.Add(new Scenario(route, match.Groups[2].Value, apPath));
                        }
                    }
                }
                catch (Exception e)
                {
                    Log.Error("Error while reading " + apPath + " for scenarios, " + e.Message);
                }
            }

            catch (Exception e)
            {
                Log.Error("Couldn't read " + apPath + " for scenarios, " + e.Message);
            }
        }
    }

    private void EditScenarioButton_Click(object sender, RoutedEventArgs e)
    {
        string routeId = ((Route)RouteList.SelectedItem).Id;
        Scenario scenario = (Scenario)ScenarioList.SelectedItem;
        #pragma warning disable CA2000
        var window = new ScenarioEditWindow(routeId, scenario);
        try
        {
            window.Show();
        }
        catch
        {
            window.Dispose();
            throw;
        }
        #pragma warning restore CA2000
    }

    private void OpenScenarioDirButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (Scenario scenario in ScenarioList.SelectedItems)
        {
            try
            {
                string? directory = scenario.ScenarioDirectory;

                if (!Directory.Exists(directory))
                {
                    directory = !string.IsNullOrEmpty(scenario.ApFileName) && File.Exists(scenario.ApFileName)
                        ? Path.GetDirectoryName(scenario.ApFileName)
                        : null;
                }

                if (directory is null)
                {
                    Log.Warning("Scenario directory for {0} does not exist", scenario.Id);
                    MessageBox.Show(LocoSwap.Language.Resources.msg_no_directory_selected, LocoSwap.Language.Resources.msg_error, MessageBoxButton.OK, MessageBoxImage.Warning);
                    continue;
                }

                OpenDirectory(directory);
            }
            catch (Exception ex)
            {
                Log.Warning("Couldn't open scenario directory for {0}: {1}", scenario.Id, ex);
                MessageBox.Show(ex.Message, LocoSwap.Language.Resources.msg_error, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private static void OpenDirectory(string path)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = "\"" + path + "\"",
            UseShellExecute = true
        });
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        bool previousCheckScenarioConsistsValue = Settings.Default.CheckScenarioConsists;

        new SettingsWindow().ShowDialog();

        if (previousCheckScenarioConsistsValue != Settings.Default.CheckScenarioConsists)
        {
            UpdateColumnVisibility();
        }
    }

    private void ScenarioList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var dataContext = ((FrameworkElement)e.OriginalSource).DataContext;
        if (dataContext is Scenario scenario)
        {
            if (RouteList.SelectedItem is null) return;
            string routeId = ((Route)RouteList.SelectedItem).Id;
            #pragma warning disable CA2000
            new ScenarioEditWindow(routeId, scenario).Show();
            #pragma warning restore CA2000
        }
    }

    private void Delete_Scenarios_Click(object sender, RoutedEventArgs e)
    {
        MessageBoxResult msgResult = MessageBox.Show(LocoSwap.Language.Resources.scenario_delete_prompt_message, LocoSwap.Language.Resources.scenario_delete_prompt_title, MessageBoxButton.YesNoCancel);
        if (msgResult == MessageBoxResult.Yes)
        {
            foreach (Scenario scenario in ScenarioList.SelectedItems)
            {
                scenario.Delete();
            }
            if (RouteList.SelectedItem is not null)
            {
                Refresh_Scenario_List();
            }
        }
    }

    private void ToggleArchiveRoutes_Click(object sender, RoutedEventArgs e)
    {
        if (ScenarioDb.DbState != ScenarioDb.State.Loaded)
        {
            MessageBoxResult msgResult = MessageBox.Show(LocoSwap.Language.Resources.archive_without_db_loaded_prompt_message, LocoSwap.Language.Resources.archive_without_db_loaded_prompt_title, MessageBoxButton.YesNoCancel);
            if (msgResult != MessageBoxResult.Yes)
            {
                return;
            }
        }
        foreach (Route route in RouteList.SelectedItems)
        {
            route.ToggleArchive();
        }
    }

    private void ArchiveAllButSelectedRoutes_Click(object sender, RoutedEventArgs e)
    {
        foreach (Route route in Routes)
        {
            if (!route.IsArchived && !RouteList.SelectedItems.Contains(route) && !(Settings.Default.DoNotAutoArchiveWorkshopRoutes && route.IsWorkshop)
                ||
                route.IsArchived && RouteList.SelectedItems.Contains(route))
            {
                route.ToggleArchive();
            }
        }
    }

    private bool RouteFilter(object item)
    {
        if (string.IsNullOrEmpty(RouteFilterTextbox.Text))
            return true;

        Route? candidateRoute = item as Route;
        if (candidateRoute is null) return true;

        string[] filteredProperties = [
                candidateRoute.Id,
                candidateRoute.Name
            ];

        return RouteFilterTextbox.Text.Split(' ').All(
            filterToken => filteredProperties.Where(
                prop => prop?.IndexOf(filterToken, StringComparison.OrdinalIgnoreCase) >= 0).ToArray().Length > 0
            );
    }

    private bool ScenarioFilter(object item)
    {
        Scenario? candidateScenario = item as Scenario;
        if (candidateScenario is null) return true;

        // Hide played scenarios ?
        if (HidePlayedScenariosCheckbox.IsChecked == true && (
            candidateScenario.Completion == ScenarioDb.ScenarioCompletion.CompletedSuccessfully ||
            candidateScenario.Completion == ScenarioDb.ScenarioCompletion.CompletedFailed)
            )
        {
            return false;
        }
        if (string.IsNullOrEmpty(ScenarioFilterTextbox.Text))
            return true;
        string[] filteredProperties = [
                candidateScenario.Id,
                candidateScenario.Name,
                candidateScenario.Description,
                candidateScenario.PlayerTrainName,
                candidateScenario.Author
            ];
        return ScenarioFilterTextbox.Text.Split(' ').All(
            filterToken => filteredProperties.Where(
                prop => prop?.IndexOf(filterToken, StringComparison.OrdinalIgnoreCase) >= 0).ToArray().Length > 0
            );
    }

    private void SafeDispatcherInvoke(Action action)
    {
        if (_isClosing) return;
        try
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            dispatcher.Invoke(action);
        }
        catch (TaskCanceledException) { }
        catch (InvalidOperationException) { }
    }

    public async void ReadScenarioDb()
    {
        try
        {
            Task readDbTask = Task.Run(ScenarioDb.ParseScenarioDb);
            Log.Debug("ReadScenarioDb is about to invoke parallel read");
            await Task.WhenAll(readDbTask).ConfigureAwait(false);
            Log.Debug("SDB is read, refreshing scenarios list");
            if (_isClosing) return;
            SafeDispatcherInvoke(() =>
            {
                if (_isClosing) return;
                CollectionViewSource.GetDefaultView(ScenarioList.ItemsSource).Refresh();
            });
        }
        catch (Exception e)
        {
            Log.Error(e, "ReadScenarioDb failed");
        }
    }

    private void OnSDBCacheUpdate(object sender, FileSystemEventArgs e)
    {
        FileInfo sdbCacheFileInfo = new(Path.Combine(Settings.Default.TsPath, "Content", "SDBCache.bin"));
        Log.Information("SDBCache.bin updated Event=Changed ! Size = " + sdbCacheFileInfo.Length);
        if (sdbCacheFileInfo.Length > 0)
        {
            ReadScenarioDb();
        }
    }

    public void RouteFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        CollectionViewSource.GetDefaultView(RouteList.ItemsSource).Refresh();
    }

    private void EmptyRouteFilter_Click(object sender, RoutedEventArgs e)
    {
        RouteFilterTextbox.Text = "";
    }

    public void ScenarioFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        CollectionViewSource.GetDefaultView(ScenarioList.ItemsSource).Refresh();
    }
    private void EmptyScenarioFilter_Click(object sender, RoutedEventArgs e)
    {
        ScenarioFilterTextbox.Text = "";
    }

    public void HidePlayedScenarioCheckboxChanged(object sender, RoutedEventArgs e)
    {
        CollectionViewSource.GetDefaultView(ScenarioList.ItemsSource).Refresh();
    }

    public void OpenManualClick(object sender, RoutedEventArgs e)
    {
        Utilities.OpenManual();
    }

    private void UpdateColumnVisibility()
    {
        if (Settings.Default.CheckScenarioConsists)
        {
            AddColumnIfNotExists(CheckScenarioConsists);
        }
        else
        {
            RemoveColumnIfExists(CheckScenarioConsists);
        }
    }

    private void AddColumnIfNotExists(GridViewColumn column)
    {
        GridView? gridView = ScenarioList.View as GridView;
        if (gridView is not null && !gridView.Columns.Contains(column))
        {
            gridView.Columns.Insert(0, column);
        }
        if (RouteList.SelectedItem is not null)
        {
            Refresh_Scenario_List();
        }
    }

    private void RemoveColumnIfExists(GridViewColumn column)
    {
        GridView? gridView = ScenarioList.View as GridView;
        if (gridView is not null && gridView.Columns.Contains(column))
        {
            gridView.Columns.Remove(column);
        }
        if (RouteList.SelectedItem is not null)
        {
            Refresh_Scenario_List();
        }
    }
}
internal static partial class RegexHelpers
{
    [GeneratedRegex(@"^(Scenarios/([a-f\d\-]{36})/)ScenarioProperties\.xml$")]
    public static partial Regex ScenarioPropFileRegex();
    [GeneratedRegex(@"[^\u0009\u000A\u000D\u0020-\uD7FF\uE000-\uFFFD\u10000-\u10FFFF]")]
    public static partial Regex InvalidXmlCharsRegex();
}
