using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using LocoSwap.Properties;

namespace LocoSwap;

public partial class SwapPresetWindow : Window
{
    public event EventHandler? ApplyClicked;
    public IReadOnlyList<SwapPresetItem> SelectedItems
    {
        get => [.. PresetList.SelectedItems.Cast<SwapPresetItem>()];
    }
    public SwapPresetWindow()
    {
        InitializeComponent();
        CollectionView PresetListview = (CollectionView)CollectionViewSource.GetDefaultView(PresetList.ItemsSource);
        PresetListview.Filter = PresetFilter;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = PresetList.SelectedItems.Cast<object>().ToArray();
        foreach (SwapPresetItem item in selected.Cast<SwapPresetItem>())
        {
            Settings.Default.Preset.List.Remove(item);
        }
        Settings.Default.Save();
    }

    private void ApplyButton_Click(object sender, RoutedEventArgs e)
    {
        ApplyClicked?.Invoke(this, new EventArgs());
    }

    private void PresetsFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        CollectionViewSource.GetDefaultView(PresetList.ItemsSource).Refresh();
    }

    private bool PresetFilter(object item)
    {
        if (string.IsNullOrEmpty(PresetsFilterTextbox.Text))
            return true;

        SwapPresetItem? candidateSwapPresetItem = item as SwapPresetItem;
        if (candidateSwapPresetItem is null) return true;

        string[] filteredProperties = [
                candidateSwapPresetItem.NewName,
                candidateSwapPresetItem.NewXmlPath,
                candidateSwapPresetItem.TargetName,
                candidateSwapPresetItem.TargetXmlPath
            ];

        return PresetsFilterTextbox.Text.Split(' ').All(
            filterToken => filteredProperties.Where(
                prop => prop?.IndexOf(filterToken, StringComparison.OrdinalIgnoreCase) >= 0).ToArray().Length > 0
            );
    }
    private void EmptyPresetFilter_Click(object sender, RoutedEventArgs e)
    {
        PresetsFilterTextbox.Text = "";
    }
}
