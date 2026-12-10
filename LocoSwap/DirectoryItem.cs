using System.Collections.ObjectModel;
using System.IO;

namespace LocoSwap;

internal sealed class DirectoryItem : ModelBase
{
    private string _name = string.Empty;
    private string _path = string.Empty;
    private bool _populated;
    private bool _isSelected;
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }
    public string Path
    {
        get => _path;
        set => SetProperty(ref _path, value);
    }
    public bool Populated
    {
        get => _populated;
        set => SetProperty(ref _populated, value);
    }
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
    public ObservableCollection<DirectoryItem> SubDirectories { get; set; }

    public DirectoryItem()
    {
        Populated = false;
        SubDirectories = [];
    }

    public void PopulateSubDirectories()
    {
        if (Populated) return;
        SubDirectories.Clear();
        var dirInfo = new DirectoryInfo(Path);

        foreach (var directory in dirInfo.GetDirectories())
        {
            var item = new DirectoryItem
            {
                Name = directory.Name,
                Path = directory.FullName
            };
            item.SubDirectories.Add(new DirectoryItem
            {
                Name = "Loading...",
                Path = "dummy"
            });

            SubDirectories.Add(item);
        }
        Populated = true;
    }
}
