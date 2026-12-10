using System.Collections.ObjectModel;
using System.Configuration;

namespace LocoSwap;

[SettingsSerializeAs(SettingsSerializeAs.Xml)]
public class SwapPresetItem : ModelBase
{
    public string TargetName { get; set; } = string.Empty;
    public string TargetXmlPath { get; set; } = string.Empty;
    public string NewName { get; set; } = string.Empty;
    public string NewXmlPath { get; set; } = string.Empty;
    public float NewLength { get; set; }
}

[SettingsSerializeAs(SettingsSerializeAs.Xml)]
public class SwapPreset
{
    public ObservableCollection<SwapPresetItem> List { get; } = new ObservableCollection<SwapPresetItem>();

    public bool Contains(string targetXmlPath)
    {
        return List.Any((item) => item.TargetXmlPath.Equals(targetXmlPath, System.StringComparison.OrdinalIgnoreCase));
    }

    public SwapPresetItem? Find(string targetXmlPath)
    {
        return List.Where((item) => item.TargetXmlPath.Equals(targetXmlPath, System.StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
    }
}
