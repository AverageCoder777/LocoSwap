using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using LocoSwap.Properties;
using Serilog;

namespace LocoSwap;

public partial class ScenarioEditWindow : Window, IDisposable
{
    internal sealed class ScenarioViewModel : ModelBase
    {
        private Route _route = null!;
        public Route Route
        {
            get => _route;
            set => SetProperty(ref _route, value);
        }
        private Scenario _scenario = null!;
        public Scenario Scenario
        {
            get => _scenario;
            set => SetProperty(ref _scenario, value);
        }
        private string _loadingInformation = "";
        public string LoadingInformation
        {
            get => _loadingInformation;
            set => SetProperty(ref _loadingInformation, value);
        }
        private int _loadingProgress;
        public int LoadingProgress
        {
            get => _loadingProgress;
            set
            {
                SetProperty(ref _loadingProgress, value);
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(LoadingGridVisibility)));
                OnPropertyChanged(new PropertyChangedEventArgs(nameof(SaveButtonEnabled)));
            }
        }
        private bool _vehicleScanInProgress;
        public Visibility LoadingGridVisibility
        {
            get => LoadingProgress < 100 ? Visibility.Visible : Visibility.Hidden;
        }
        public bool SaveButtonEnabled
        {
            get => LoadingProgress >= 100;
        }
        public bool VehicleScanInProgress
        {
            get => _vehicleScanInProgress;
            set => SetProperty(ref _vehicleScanInProgress, value);
        }

        public ObservableCollection<Consist> Consists { get; set; } = [];
        public ObservableCollection<ScenarioVehicle> Vehicles { get; set; } = [];
        public ObservableCollection<DirectoryItem> Directories { get; set; } = [];
        public ObservableCollection<AvailableVehicle> AvailableVehicles { get; set; } = [];
    }

    private readonly string RouteId;
    private readonly ScenarioViewModel ViewModel;
    private int? pendingConsistIndex;
    private int? pendingVehicleIndex;
    private CancellationTokenSource? ScanCancellationTokenSource;
    private bool _isClosing;
    private SwapPresetWindow? PresetWindow;
    private bool _disposed;

    public ScenarioEditWindow(string routeId, Scenario scenario)
    {
        InitializeComponent();
        RouteId = routeId;
        ViewModel = new ScenarioViewModel();
        DataContext = ViewModel;
        ViewModel.Route = new Route(RouteId);
        ViewModel.Scenario = scenario;
        VehicleAvailibility.ClearTable();
        ReadScenario();
        Closed += On_ScenarioEditWindow_Closed;
    }
    private void On_ScenarioEditWindow_Closed(object? sender, EventArgs e)
    {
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
            if (ScanCancellationTokenSource is not null)
            {
                if (!ScanCancellationTokenSource.IsCancellationRequested)
                {
                    ScanCancellationTokenSource.Cancel();
                }
                ScanCancellationTokenSource.Dispose();
                ScanCancellationTokenSource = null;
            }
        }

        _disposed = true;
    }
    public void SelectConsistAndVehicle(int consistIndex, int vehicleIndex)
    {
        pendingConsistIndex = consistIndex;
        pendingVehicleIndex = vehicleIndex;
        ApplyPendingSelection();
    }

    private void ApplyPendingSelection()
    {
        if (pendingConsistIndex.HasValue && pendingConsistIndex.Value >= 0 && pendingConsistIndex.Value < ConsistListBox.Items.Count)
        {
            ConsistListBox.SelectedIndex = pendingConsistIndex.Value;
            pendingConsistIndex = null;
        }
        if (pendingVehicleIndex.HasValue && pendingVehicleIndex.Value >= 0 && pendingVehicleIndex.Value < VehicleListBox.Items.Count)
        {
            VehicleListBox.SelectedIndex = pendingVehicleIndex.Value;
            pendingVehicleIndex = null;
        }
    }

    private bool AvailableVehicleFilter(object item)
    {
        if (string.IsNullOrEmpty(AvailableVehicleFilterTextbox.Text))
            return true;

        return AvailableVehicleFilterTextbox.Text.Split(' ').All(
            filterToken => (item as AvailableVehicle)?.DisplayName?.IndexOf(filterToken, StringComparison.OrdinalIgnoreCase) >= 0
            );
    }
    private void EmptyAvailableVehicleFilter_Click(object sender, RoutedEventArgs e)
    {
        AvailableVehicleFilterTextbox.Text = "";
    }

    private void SafeDispatcherInvoke(Action action)
    {
        if (_isClosing) return;
        try
        {
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished) return;
            if (dispatcher.CheckAccess())
            {
                action();
            }
            else
            {
                dispatcher.Invoke(action);
            }
        }
        catch (TaskCanceledException) { }
        catch (InvalidOperationException) { }
    }

    public async void ReadScenario()
    {
        try
        {
            IProgress<int> progress = new Progress<int>(value => { ViewModel.LoadingProgress = value; });
            ViewModel.LoadingInformation = LocoSwap.Language.Resources.reading_scenario_files;

            List<Task> tasks = new List<Task>();
            var readConsistsTask = Task.Run(() =>
            {
                ViewModel.Scenario.ReadScenario(progress);
                var ret = ViewModel.Scenario.GetConsists(progress);

                SafeDispatcherInvoke(delegate
                {
                    if (_isClosing) return;
                    ViewModel.Consists.Clear();
                    foreach (Consist consist in ret)
                    {
                        ViewModel.Consists.Add(consist);
                    }
                    ApplyPendingSelection();
                });
            });
            var populateDirectoryTask = Task.Run(() =>
            {
                DirectoryItem rootNode = new DirectoryItem
                {
                    Name = "Assets",
                    Path = Path.Combine(Settings.Default.TsPath, "Assets")
                };
                rootNode.PopulateSubDirectories();

                SafeDispatcherInvoke(delegate
                {
                    if (_isClosing) return;
                    foreach (DirectoryItem item in rootNode.SubDirectories)
                    {
                        ViewModel.Directories.Add(item);
                    }
                });
            });

            await Task.WhenAll(readConsistsTask, populateDirectoryTask).ConfigureAwait(false);
            if (_isClosing) return;
            progress.Report(100);
        }
        catch (Exception e)
        {
            Log.Error(e, "ReadScenario failed");
        }
    }

    private void ConsistListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        ViewModel.Vehicles.Clear();
        foreach (ScenarioVehicle vehicle in ((Consist)ConsistListBox.SelectedItem).Vehicles)
        {
            ViewModel.Vehicles.Add(vehicle);
        }
    }

    private void VehicleListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // This function will react to the selection of an unfound scenario vehicle by checking if the asset folder of the vehicle exists.
        // This would be an indication that the player may already have a similar vehicle in his collection.
        // We hint him by selecting said folder in the explorer tree view.

        ScenarioVehicle selectedScenarioVehicle = (ScenarioVehicle)VehicleListBox.SelectedItem;

        if (selectedScenarioVehicle is null || selectedScenarioVehicle.Exists == VehicleExistance.Found) return;

        string[] splittedPath = selectedScenarioVehicle.XmlPath.Split(Path.DirectorySeparatorChar);

        if (splittedPath.Length < 2) return;

        TreeView dt = DirectoryTree;
        // Start with the first level
        DirectoryItem? currentItem = null;
        TreeViewItem? currentTreeViewItem = null;
        int index = 0;

        while (index < splittedPath.Length)
        {
            string currentDirectoryName = splittedPath[index];

            if (currentItem is null)
            {
                // If currentItem is null, it means we are at the beginning or the previous item was not found.
                // We need to find the corresponding item in the TreeView.
                currentItem = dt.ItemContainerGenerator.Items
                    .FirstOrDefault(p => ((DirectoryItem)p).Name == currentDirectoryName) as DirectoryItem;

                if (currentItem is not null)
                {
                    // If the item is found, get the corresponding TreeViewItem.
                    currentItem.PopulateSubDirectories();
                    currentTreeViewItem = dt.ItemContainerGenerator.ContainerFromItem(currentItem) as TreeViewItem;

                    if (currentTreeViewItem is not null)
                    {
                        // Expand and select the item.
                        currentTreeViewItem.IsExpanded = true;
                        currentTreeViewItem.IsSelected = true;
                        currentTreeViewItem.UpdateLayout();
                    }
                }
            }
            else
            {
                // If currentItem is not null, it means we have already found the previous item.
                // We can now search for the corresponding subdirectory.
                DirectoryItem? subdirectory = currentItem.SubDirectories
                    .FirstOrDefault(p => p.Name == currentDirectoryName);

                if (subdirectory is not null)
                {
                    // If the subdirectory is found, get the corresponding TreeViewItem.
                    subdirectory.PopulateSubDirectories();
                    currentTreeViewItem = currentTreeViewItem?.ItemContainerGenerator.ContainerFromItem(subdirectory) as TreeViewItem;

                    if (currentTreeViewItem is not null)
                    {
                        // Expand and select the item.
                        currentTreeViewItem.IsExpanded = true;
                        currentTreeViewItem.IsSelected = true;
                        currentTreeViewItem.UpdateLayout();
                    }

                    // Move to the next subdirectory.
                    currentItem = subdirectory;
                }
                else
                {
                    // If the subdirectory is not found, exit the loop.
                    break;
                }
            }

            // Move to the next item in splittedPath.
            index++;
        }
    }

    private void TreeView_Expanded(object sender, RoutedEventArgs e)
    {
        TreeViewItem tvi = (TreeViewItem)e.OriginalSource;

        // Focus to avoid undesired scroll to previously selected node
        tvi.Focus();

        DirectoryItem? selected = tvi.Header as DirectoryItem;
        selected?.PopulateSubDirectories();
    }

    private void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        DirectoryItem? selected = DirectoryTree.SelectedItem as DirectoryItem;
        if (selected is null)
        {
            MessageBox.Show(
                LocoSwap.Language.Resources.msg_no_directory_selected,
                LocoSwap.Language.Resources.msg_message,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        LookupVehicles(selected.Path);
    }

    private async void LookupVehicles(string path)
    {
        // Cancel any previous scan and reset state.
        try { ScanCancellationTokenSource?.Cancel(); } catch { }
        try { ScanCancellationTokenSource?.Dispose(); } catch { }
        ScanCancellationTokenSource = new CancellationTokenSource();
        var token = ScanCancellationTokenSource.Token;

        IProgress<int> progress = new Progress<int>(value =>
        {
            if (_isClosing) return;
            var v = value == 0 ? value : Math.Max(value, ViewModel.LoadingProgress);
            if (v > ViewModel.LoadingProgress) ViewModel.LoadingProgress = v;
        });

        ViewModel.VehicleScanInProgress = true;
        ViewModel.LoadingProgress = 0;
        ViewModel.AvailableVehicles.Clear();
        ViewModel.LoadingInformation = LocoSwap.Language.Resources.scanning_bin_files;

        // Disable sorting while scanning; re-enable and refresh once at the end.
        CollectionViewSource? availableVehiclesSource = null;
        try
        {
            availableVehiclesSource = (CollectionViewSource)Resources["AvailableVehiclesSource"];
            availableVehiclesSource.SortDescriptions.Clear();
        }
        catch { }

        List<string> files;
        List<string> apFiles;
        try { files = [.. Utilities.EnumerateFilesRecursive(path, "*.bin")]; }
        catch (Exception ex) { Log.Error(ex, "Failed to enumerate .bin files under {0}", path); files = []; }
        files = [.. files.Where(f => f.Contains("RailVehicles", StringComparison.OrdinalIgnoreCase))];
        try { apFiles = [.. Utilities.EnumerateFilesRecursive(path, "*.ap")]; }
        catch (Exception ex) { Log.Error(ex, "Failed to enumerate .ap files under {0}", path); apFiles = []; }

        var foundVehicles = new ConcurrentQueue<AvailableVehicle>();
        bool abort = false;
        int dop = Math.Max(1, Math.Min(8, Environment.ProcessorCount));

        if (!abort && !token.IsCancellationRequested && !_isClosing)
        {
            ViewModel.LoadingInformation = LocoSwap.Language.Resources.scanning_bin_files;
            var startDateTime = DateTime.Now;
            try
            {
                progress.Report(0);
                using (var semaphore = new SemaphoreSlim(dop))
                {
                    var tasks = files.Select(async (fullBin, index) =>
                    {
                        await semaphore.WaitAsync(token).ConfigureAwait(false);
                        try
                        {
                            if (token.IsCancellationRequested) return;
                            var binPath = fullBin.Replace(Settings.Default.TsPath + "\\Assets\\", "", StringComparison.OrdinalIgnoreCase);
                            try
                            {
                                Log.Debug("Try: {0}", binPath);
                                var vehicle = await AvailableVehicle.CreateAsync(binPath, true, cancellationToken: token).ConfigureAwait(false);
                                foundVehicles.Enqueue(vehicle);
                                Log.Debug("Found: {0}", vehicle.Name);
                            }
                            catch (Exception e)
                            {
                                Log.Debug(e, "Failed to load vehicle from {0}", binPath);
                            }

                            if (index % 16 == 0 || index == files.Count - 1)
                                progress.Report((int)Math.Ceiling((float)(index + 1) / Math.Max(1, files.Count) * 100));
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    }).ToArray();

                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }
                var endDateTime = DateTime.Now;
                Log.Debug(".bin scan took {0} seconds", (endDateTime - startDateTime).TotalSeconds);
            }
            catch (OperationCanceledException)
            {
                Log.Debug("Operation cancelled during .bin scan");
                abort = true;
            }
            catch (Exception ex)
            {
                Log.Error(ex, ".bin scan failed");
                abort = true;
            }

            if (!foundVehicles.IsEmpty && !_isClosing)
            {
                var batch = new List<AvailableVehicle>();
                while (foundVehicles.TryDequeue(out var v)) batch.Add(v);
                if (batch.Count > 0)
                {
                    SafeDispatcherInvoke(() => { foreach (var v in batch) ViewModel.AvailableVehicles.Add(v); });
                }
            }
        }

        if (!abort && !token.IsCancellationRequested && !_isClosing)
        {
            ViewModel.LoadingProgress = 0;
            ViewModel.LoadingInformation = LocoSwap.Language.Resources.scanning_ap_files;
            var startDateTime = DateTime.Now;
            try
            {
                using (var semaphore = new SemaphoreSlim(dop))
                {
                    foreach (var item in apFiles.Select((value, i) => (value, i)))
                    {
                        token.ThrowIfCancellationRequested();

                        Log.Debug("Trying ap file {0}", item.value);
                        List<ZipArchiveEntry> binEntries;
                        string basePath;
                        var entryData = new List<Tuple<string, byte[]>>();
                        try
                        {
                            using var zipFile = ZipFile.OpenRead(item.value);
                            binEntries = [.. zipFile.Entries.Where(entry =>
                                    entry.FullName.StartsWith("railvehicles/", StringComparison.InvariantCultureIgnoreCase) &&
                                    entry.FullName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))];
                            if (binEntries.Count == 0)
                            {
                                binEntries = zipFile.Entries.Where(entry =>
                                    entry.FullName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase)).ToList();
                            }

                            basePath = Path.GetDirectoryName(item.value)!.Replace(Settings.Default.TsPath + "\\Assets\\", "", StringComparison.OrdinalIgnoreCase);
                            foreach (var binEntry in binEntries)
                            {
                                using var entryStream = binEntry.Open();
                                using var ms = new MemoryStream();
                                entryStream.CopyTo(ms);
                                entryData.Add(Tuple.Create(
                                    Path.Combine(basePath, binEntry.FullName.Replace('/', '\\')),
                                    ms.ToArray()));
                            }
                        }
                        catch (InvalidDataException ide)
                        {
                            Log.Warning(ide, "Corrupted .ap archive skipped: {0}", item.value);
                            continue;
                        }
                        catch (Exception ex)
                        {
                            Log.Warning(ex, "Failed to open .ap archive: {0}", item.value);
                            continue;
                        }

                        var binCount = Math.Max(1, entryData.Count);
                        Log.Debug("There are {0} bin entries", entryData.Count);

                        var entryTasks = entryData.Select(async (entry, i) =>
                        {
                            await semaphore.WaitAsync(token).ConfigureAwait(false);
                            try
                            {
                                if (token.IsCancellationRequested) return;
                                var binPath = entry.Item1;
                                try
                                {
                                    Log.Debug("Try {0}", binPath);
                                    var vehicle = await AvailableVehicle.CreateAsync(binPath, true, entry.Item2, token).ConfigureAwait(false);
                                    foundVehicles.Enqueue(vehicle);
                                    VehicleAvailibility.MarkAvailable(vehicle, true, item.value, binEntries[i].FullName);
                                }
                                catch (Exception ex)
                                {
                                    Log.Debug(ex, "Failed to load vehicle from {0}", binPath);
                                }

                                if (i % 8 == 0 || i == entryData.Count - 1)
                                {
                                    var baseProgress = (int)Math.Ceiling((float)item.i / Math.Max(1, apFiles.Count) * 100);
                                    var ownProgress = (int)Math.Ceiling((float)i / binCount * 100 / Math.Max(1, apFiles.Count));
                                    progress.Report(Math.Min(100, baseProgress + ownProgress));
                                }
                            }
                            finally
                            {
                                semaphore.Release();
                            }
                        }).ToArray();

                        await Task.WhenAll(entryTasks).ConfigureAwait(false);

                        if (!foundVehicles.IsEmpty && !_isClosing)
                        {
                            var batch = new List<AvailableVehicle>();
                            while (foundVehicles.TryDequeue(out var v)) batch.Add(v);
                            if (batch.Count > 0)
                            {
                                SafeDispatcherInvoke(() => { foreach (var v in batch) ViewModel.AvailableVehicles.Add(v); });
                            }
                        }

                        token.ThrowIfCancellationRequested();
                    }
                }
                var endDateTime = DateTime.Now;
                Log.Debug(".ap scan took {0} seconds", (endDateTime - startDateTime).TotalSeconds);
            }
            catch (OperationCanceledException)
            {
                Log.Debug("Operation cancelled during .ap scan");
                abort = true;
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "Exception caught during .ap scan");
                abort = true;
            }
        }

        if (!foundVehicles.IsEmpty && !_isClosing)
        {
            var batch = new List<AvailableVehicle>();
            while (foundVehicles.TryDequeue(out var v)) batch.Add(v);
            if (batch.Count > 0)
            {
                SafeDispatcherInvoke(() => { foreach (var v in batch) ViewModel.AvailableVehicles.Add(v); });
            }
        }

        try
        {
            if (!_isClosing)
            {
                SafeDispatcherInvoke(() =>
                {
                    ViewModel.LoadingProgress = 100;
                    ViewModel.VehicleScanInProgress = false;
                });
            }
        }
        catch { }

        try
        {
            if (availableVehiclesSource is not null)
            {
                if (availableVehiclesSource.SortDescriptions.Count == 0)
                    availableVehiclesSource.SortDescriptions.Add(new SortDescription("DisplayName", ListSortDirection.Ascending));
                availableVehiclesSource.View?.Refresh();
            }
        }
        catch { }

        try
        {
            SafeDispatcherInvoke(() =>
            {
                CollectionView AvailableVehicleListview = (CollectionView)CollectionViewSource.GetDefaultView(AvailableVehicleListBox.ItemsSource);
                AvailableVehicleListview?.Filter = AvailableVehicleFilter;
            });
        }
        catch { }

        try { ScanCancellationTokenSource?.Dispose(); } catch { }
        ScanCancellationTokenSource = null;
    }

    private void InsertButton_Click(bool after)
    {
        if (AvailableVehicleListBox.SelectedItem is null || VehicleListBox.SelectedItem is null)
        {
            MessageBox.Show(
                LocoSwap.Language.Resources.msg_no_vehicle_selected,
                LocoSwap.Language.Resources.msg_message,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var insertIndex = after ? (VehicleListBox.SelectedIndex + 1) : VehicleListBox.SelectedIndex;

        Consist consist = (Consist)ConsistListBox.SelectedItem;
        AvailableVehicle newVehicle = (AvailableVehicle)AvailableVehicleListBox.SelectedItem;

        ScenarioVehicle vehicle = ViewModel.Scenario.InsertVehicle(consist.Idx, insertIndex, newVehicle);
        consist.Vehicles.Insert(insertIndex, vehicle);
        for (var i = 0; i < consist.Vehicles.Count; i++)
        {
            consist.Vehicles[i].Idx = i;
        }

        ViewModel.Vehicles.Clear();
        foreach (ScenarioVehicle scenarioVehicle in ((Consist)ConsistListBox.SelectedItem).Vehicles)
        {
            ViewModel.Vehicles.Add(scenarioVehicle);
        }

        return;
    }

    private void InsertBeforeButton_Click(object sender, RoutedEventArgs e)
    {
        InsertButton_Click(false);
    }

    private void InsertAfterButton_Click(object sender, RoutedEventArgs e)
    {
        InsertButton_Click(true);
    }

    private void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (VehicleListBox.SelectedItems.Count == 0)
        {
            MessageBox.Show(
                LocoSwap.Language.Resources.msg_no_vehicle_selected,
                LocoSwap.Language.Resources.msg_message,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Consist consist = (Consist)ConsistListBox.SelectedItem;

        if (consist.Vehicles.Count == VehicleListBox.SelectedItems.Count)
        {
            MessageBox.Show(
                LocoSwap.Language.Resources.msg_consist_empty,
                LocoSwap.Language.Resources.msg_message,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        foreach (ScenarioVehicle vehicle in VehicleListBox.SelectedItems)
        {
            ViewModel.Scenario.RemoveVehicle(consist.Idx, vehicle.Idx);
            consist.Vehicles.RemoveAt(vehicle.Idx);
            for (var i = 0; i < consist.Vehicles.Count; i++)
            {
                consist.Vehicles[i].Idx = i;
            }
        }

        ViewModel.Vehicles.Clear();
        foreach (ScenarioVehicle scenarioVehicle in ((Consist)ConsistListBox.SelectedItem).Vehicles)
        {
            ViewModel.Vehicles.Add(scenarioVehicle);
        }
    }

    private void ReplaceButton_Click(object sender, RoutedEventArgs e)
    {
        if (VehicleListBox.SelectedItems.Count == 0 || AvailableVehicleListBox.SelectedItem is null)
        {
            MessageBox.Show(
                LocoSwap.Language.Resources.msg_no_vehicle_selected,
                LocoSwap.Language.Resources.msg_message,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Consist consist = (Consist)ConsistListBox.SelectedItem;
        IEnumerable<ScenarioVehicle> oldVehicles = VehicleListBox.SelectedItems.Cast<ScenarioVehicle>();
        AvailableVehicle newVehicle = (AvailableVehicle)AvailableVehicleListBox.SelectedItem;

        foreach (var vehicle in oldVehicles)
        {
            vehicle.CopyFrom(newVehicle);
            ViewModel.Scenario.ReplaceVehicle(consist.Idx, vehicle.Idx, newVehicle);
            ViewModel.Scenario.ChangeVehicleNumber(consist.Idx, vehicle.Idx, vehicle.Number);
            vehicle.PossibleSubstitutionDisplayName = string.Empty;
        }
        consist.DetermineCompletenessAfterReplace();
    }

    private async void SaveScenario()
    {
        try
        {
            ViewModel.LoadingInformation = LocoSwap.Language.Resources.saving_scenario;
            ViewModel.LoadingProgress = 20;
            Exception? saveError = null;
            var task = Task.Run(() =>
            {
                try
                {
                    ViewModel.Scenario.Save();
                }
                catch (Exception ex)
                {
                    Log.Error(ex, "SaveScenario failed");
                    saveError = ex;
                    return false;
                }
                return true;
            });
            var result = await task.ConfigureAwait(false);
            if (_isClosing) return;
            ViewModel.LoadingProgress = 100;
            if (result)
            {
                MessageBox.Show(
                    LocoSwap.Language.Resources.msg_scenario_saved,
                    LocoSwap.Language.Resources.msg_message,
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show(
                    saveError is not null ? saveError.Message : LocoSwap.Language.Resources.msg_write_access_denied,
                    LocoSwap.Language.Resources.msg_error,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "SaveScenario failed");
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        SaveScenario();

    }

    private void AvailableVehicleNumberListButton_Click(object sender, RoutedEventArgs e)
    {
        AvailableVehicle vehicle = (AvailableVehicle)AvailableVehicleListBox.SelectedItem;
        if (vehicle is null) return;
        VehicleNumberSelectionWindow window = new(vehicle.NumberingList, VehicleNumberSelectionWindow.WindowType.List);
        window.ShowDialog();
    }

    private void ChangeNumberButton_Click(object sender, RoutedEventArgs e)
    {
        List<string> list = [LocoSwap.Language.Resources.numbering_list_not_found];
        Consist consist = (Consist)ConsistListBox.SelectedItem;
        ScenarioVehicle vehicle = (ScenarioVehicle)VehicleListBox.SelectedItem;
        try
        {
            AvailableVehicle actualVehicle = new(Path.ChangeExtension(vehicle.XmlPath, "bin"));
            list = actualVehicle.NumberingList;
        }
        catch (Exception)
        {

        }

        VehicleNumberSelectionWindow window = new(list, VehicleNumberSelectionWindow.WindowType.Selection, vehicle.Number);
        window.ShowDialog();

        if (window.DialogResult == true)
        {
            var number = window.SelectedNumber;
            vehicle.Number = number;
            ViewModel.Scenario.ChangeVehicleNumber(consist.Idx, vehicle.Idx, number);
        }
    }

    private void AvailableVehiclesClearButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.AvailableVehicles.Clear();
    }

    private void ReplaceIdenticalButton_Click(object sender, RoutedEventArgs e)
    {
        if (VehicleListBox.SelectedItems.Count == 0 || AvailableVehicleListBox.SelectedItem is null)
        {
            MessageBox.Show(
                LocoSwap.Language.Resources.msg_no_vehicle_selected,
                LocoSwap.Language.Resources.msg_message,
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (AddAsRule.IsChecked == true)
        {
            AddToRules(true);
        }

        Dictionary<string, bool> identicalXmlPathList = new Dictionary<string, bool>();
        foreach (ScenarioVehicle vehicle in VehicleListBox.SelectedItems)
        {
            identicalXmlPathList[vehicle.XmlPath] = true;
        }

        AvailableVehicle newVehicle = (AvailableVehicle)AvailableVehicleListBox.SelectedItem;

        foreach (Consist consist in ViewModel.Consists)
        {
            foreach (ScenarioVehicle vehicle in consist.Vehicles)
            {
                if (identicalXmlPathList.ContainsKey(vehicle.XmlPath))
                {
                    vehicle.CopyFrom(newVehicle);
                    ViewModel.Scenario.ReplaceVehicle(consist.Idx, vehicle.Idx, newVehicle);
                    ViewModel.Scenario.ChangeVehicleNumber(consist.Idx, vehicle.Idx, vehicle.Number);
                    vehicle.PossibleSubstitutionDisplayName = string.Empty;

                    consist.DetermineCompletenessAfterReplace();
                }
            }
        }

    }

    private void CancelScanningButton_Click(object sender, RoutedEventArgs e)
    {
        ScanCancellationTokenSource?.Cancel();
    }

    private static readonly CompositeFormat MsgVehicleAlreadyInRulesFormat =
    CompositeFormat.Parse(LocoSwap.Language.Resources.msg_vehicle_already_in_rules);
    private static readonly CompositeFormat MsgCannotLoadVehicleFormat =
    CompositeFormat.Parse(LocoSwap.Language.Resources.msg_cannot_load_vehicle);

    private void AddToRules(bool overwriteWithoutPrompting)
    {
        List<ScenarioVehicle> targetVehicleList = [];
        foreach (ScenarioVehicle vehicle in VehicleListBox.SelectedItems)
        {
            if (targetVehicleList.Contains(vehicle)) continue;
            if (!overwriteWithoutPrompting && Settings.Default.Preset.Contains(vehicle.XmlPath))
            {
                var result = MessageBox.Show(
                    string.Format(CultureInfo.CurrentCulture, MsgVehicleAlreadyInRulesFormat, vehicle.Name),
                    LocoSwap.Language.Resources.msg_message,
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                switch (result)
                {
                    case MessageBoxResult.Yes:
                        targetVehicleList.Add(vehicle);
                        break;
                    case MessageBoxResult.No:
                        break;
                    default:
                        return;
                }
            }
            else
            {
                targetVehicleList.Add(vehicle);
            }
        }

        AvailableVehicle newVehicle = (AvailableVehicle)AvailableVehicleListBox.SelectedItem;
        foreach (ScenarioVehicle vehicle in targetVehicleList)
        {
            var existingItem = Settings.Default.Preset.Find(vehicle.XmlPath);
            if (existingItem is not null)
            {
                Settings.Default.Preset.List.Remove(existingItem);
            }
            Settings.Default.Preset.List.Add(new SwapPresetItem()
            {
                TargetName = vehicle.Name,
                TargetXmlPath = vehicle.XmlPath,
                NewName = newVehicle.DisplayName,
                NewXmlPath = newVehicle.XmlPath,
                NewLength = newVehicle.Length
            });
        }
        Settings.Default.Save();
    }

    private void AddToRulesButton_Click(object sender, RoutedEventArgs e)
    {
        if (VehicleListBox.SelectedItems.Count == 0 || AvailableVehicleListBox.SelectedItem is null)
        {
            MessageBox.Show(
                    LocoSwap.Language.Resources.msg_no_vehicle_selected,
                LocoSwap.Language.Resources.msg_message,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        AddToRules(false);

        BringUpPresetWindow();
    }

    private void PresetButton_Click(object sender, RoutedEventArgs e)
    {
        BringUpPresetWindow();
    }

    private void BringUpPresetWindow()
    {
        if (PresetWindow is not null)
        {
            PresetWindow.Activate();
            return;
        }
        PresetWindow = new SwapPresetWindow();
        PresetWindow.ApplyClicked += PresetWindow_ApplyClicked;
        PresetWindow.Closed += PresetWindow_Closed;
        PresetWindow.Show();
    }

    private void PresetWindow_ApplyClicked(object? sender, EventArgs e)
    {
        var selectedPresetRules = PresetWindow!.SelectedItems;
        Dictionary<string, AvailableVehicle> availableVehicles = [];
        foreach (var item in selectedPresetRules)
        {
            var binPath = Path.ChangeExtension(item.NewXmlPath, "bin");
            try
            {
                availableVehicles[item.NewXmlPath] = new AvailableVehicle(binPath);
            }
            catch (Exception)
            {
                MessageBox.Show(
                    string.Format(CultureInfo.CurrentCulture, MsgCannotLoadVehicleFormat, item.NewName),
                    LocoSwap.Language.Resources.msg_error,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        foreach (Consist consist in ViewModel.Consists)
        {
            foreach (ScenarioVehicle vehicle in consist.Vehicles)
            {
                var rule = selectedPresetRules.FirstOrDefault((item) => item.TargetXmlPath.Equals(vehicle.XmlPath, StringComparison.OrdinalIgnoreCase));
                if (rule is null) continue;
                vehicle.CopyFrom(availableVehicles[rule.NewXmlPath]);
                ViewModel.Scenario.ReplaceVehicle(consist.Idx, vehicle.Idx, availableVehicles[rule.NewXmlPath]);
                ViewModel.Scenario.ChangeVehicleNumber(consist.Idx, vehicle.Idx, vehicle.Number);
                vehicle.PossibleSubstitutionDisplayName = string.Empty;

                consist.DetermineCompletenessAfterReplace();
            }
        }

        MessageBox.Show(
            LocoSwap.Language.Resources.msg_swap_completed,
            LocoSwap.Language.Resources.msg_message,
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void PresetWindow_Closed(object? sender, EventArgs e)
    {
        PresetWindow = null;
    }

    private void Window_Closed(object sender, EventArgs e)
    {
        _isClosing = true;
        if (ScanCancellationTokenSource is not null)
        {
            try { ScanCancellationTokenSource.Cancel(); } catch { }
        }
        PresetWindow?.Close();
    }

    private void FlipButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedVehicles = VehicleListBox.SelectedItems;
        Consist consist = (Consist)ConsistListBox.SelectedItem;
        foreach (ScenarioVehicle vehicle in selectedVehicles)
        {
            vehicle.Flipped = !vehicle.Flipped;
            Log.Debug("consist {0}, vehicle {1}, flipped = {2}", consist.Idx, vehicle.Idx, vehicle.Flipped);
            ViewModel.Scenario.ChangeVehicleFlipped(consist.Idx, vehicle.Idx, vehicle.Flipped);
        }
        MessageBox.Show(LocoSwap.Language.Resources.msg_flip_completed,
            LocoSwap.Language.Resources.msg_message,
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void AllVehiclesListButton_Click(object sender, RoutedEventArgs e)
    {
        Dictionary<string, ScenarioVehicle> dict = new Dictionary<string, ScenarioVehicle>();
        foreach (Consist consist in ViewModel.Consists)
        {
            foreach (ScenarioVehicle vehicle in consist.Vehicles)
            {
                string identifier;
                if (vehicle.IsReskin)
                {
                    identifier = vehicle.ReskinXmlPath;
                }
                else
                {
                    identifier = vehicle.XmlPath;
                }
                dict.TryAdd(identifier, vehicle);
            }
        }
        List<ScenarioVehicle> list = [];
        foreach (KeyValuePair<string, ScenarioVehicle> kvpair in dict)
        {
            list.Add(kvpair.Value);
        }
        AllVehiclesWindow window = new(list);
        window.ShowDialog();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key >= Key.A && e.Key <= Key.Z)
        {
            int index = e.Key - Key.A;
            char ch = 'a';
            ch += (char)index;

            foreach (DirectoryItem dir in DirectoryTree.Items)
            {
                if (dir.Name.Length > 0 && char.ToLowerInvariant(dir.Name[0]) == ch)
                {
                    dir.IsSelected = true;
                    TreeViewItem? tvi = DirectoryTree.ItemContainerGenerator.ContainerFromItem(dir) as TreeViewItem;
                    tvi?.BringIntoView();
                    break;
                }
            }
        }
    }

    private void ApplyAllRulesOnlyOnMissingStock_Click(object sender, RoutedEventArgs e)
    {
        ApplyAllRules(true);
    }

    private void ApplyAllRulesOnAllStock_Click(object sender, RoutedEventArgs e)
    {
        ApplyAllRules(false);
    }

    private void ApplyAllRules(bool onlyOnMissingStock)
    {
        Dictionary<string, AvailableVehicle> availableVehicles = [];

        foreach (Consist consist in ViewModel.Consists)
        {
            if (!onlyOnMissingStock || consist.IsComplete != ConsistVehicleExistance.Found && consist.IsComplete != ConsistVehicleExistance.FullyReplaced)
            {
                foreach (ScenarioVehicle vehicle in consist.Vehicles)
                {
                    if (vehicle.Exists != VehicleExistance.Missing && !onlyOnMissingStock || vehicle.Exists == VehicleExistance.MissingWithRule)
                    {
                        var item = Settings.Default.Preset.Find(vehicle.XmlPath);

                        if (item is not null)
                        {
                            var binPath = Path.ChangeExtension(item.NewXmlPath, "bin");

                            if (!availableVehicles.ContainsKey(item.NewXmlPath))
                            {
                                try
                                {
                                    availableVehicles[item.NewXmlPath] = new AvailableVehicle(binPath);
                                }
                                catch (Exception)
                                {
                                    MessageBox.Show(
                                        string.Format(CultureInfo.CurrentCulture, MsgCannotLoadVehicleFormat, item.NewName),
                                        LocoSwap.Language.Resources.msg_error,
                                        MessageBoxButton.OK, MessageBoxImage.Warning);
                                    return;
                                }
                            }

                            vehicle.CopyFrom(availableVehicles[item.NewXmlPath]);
                            ViewModel.Scenario.ReplaceVehicle(consist.Idx, vehicle.Idx, availableVehicles[item.NewXmlPath]);
                            ViewModel.Scenario.ChangeVehicleNumber(consist.Idx, vehicle.Idx, vehicle.Number);
                            vehicle.PossibleSubstitutionDisplayName = string.Empty;
                            consist.DetermineCompletenessAfterReplace();
                        }
                    }
                }
            }
        }
    }

    public void AvailableVehiclesFilterTextChanged(object sender, TextChangedEventArgs e)
    {
        CollectionViewSource.GetDefaultView(AvailableVehicleListBox.ItemsSource).Refresh();
    }
    public void OpenManualClick(object sender, RoutedEventArgs e)
    {
        Utilities.OpenManual();
    }
}
