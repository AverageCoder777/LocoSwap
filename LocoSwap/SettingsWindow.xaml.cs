using System.Collections.ObjectModel;
using System.Windows;
using LocoSwap.Properties;
using Serilog;

namespace LocoSwap
{
    /// <summary>
    /// Interaction logic for SettingsWindow.xaml
    /// </summary>
    public partial class SettingsWindow : Window
    {
        public class LanguageListItem
        {
            public string Name { get; set; }
            public string Value { get; set; }
        }

        public class ThemeListItem
        {
            public string Name { get; set; }
            public string Value { get; set; }
        }

        public ObservableCollection<LanguageListItem> LanguageList { get; } = new ObservableCollection<LanguageListItem>();
        public ObservableCollection<ThemeListItem> ThemeList { get; } = new ObservableCollection<ThemeListItem>();

        public SettingsWindow()
        {
            InitializeComponent();
            DataContext = this;
            LanguageList.Add(new LanguageListItem
            {
                Name = LocoSwap.Language.Resources.use_system_language,
                Value = ""
            });
            LanguageList.Add(new LanguageListItem
            {
                Name = "Deutsch",
                Value = "de"
            });
            LanguageList.Add(new LanguageListItem
            {
                Name = "English",
                Value = "en"
            });
            LanguageList.Add(new LanguageListItem
            {
                Name = "Français",
                Value = "fr"
            });
            LanguageList.Add(new LanguageListItem
            {
                Name = "Italiano",
                Value = "it"
            });
            LanguageList.Add(new LanguageListItem
            {
                Name = "Nederlands",
                Value = "nl"
            });
            LanguageList.Add(new LanguageListItem
            {
                Name = "Русский",
                Value = "ru"
            });

            ThemeList.Add(new ThemeListItem
            {
                Name = LocoSwap.Language.Resources.theme_system,
                Value = "System"
            });
            ThemeList.Add(new ThemeListItem
            {
                Name = LocoSwap.Language.Resources.theme_light,
                Value = "Light"
            });
            ThemeList.Add(new ThemeListItem
            {
                Name = LocoSwap.Language.Resources.theme_dark,
                Value = "Dark"
            });
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void TsPathBrowseButton_Click(object sender, RoutedEventArgs e)
        {
            Utilities.ChangeTsPath();
        }

        private void LanguageComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            Log.Debug("Change language to {0}", Settings.Default.Language);
            var app = (App)Application.Current;
            App.SetLanguageDictionary();
        }

        private void ThemeComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (ThemeComboBox.SelectedValue is string theme)
            {
                Log.Debug("Change theme to {0}", theme);
                Settings.Default.Theme = theme;
                Application.Current.ThemeMode = theme switch
                {
                    "Light" => System.Windows.ThemeMode.Light,
                    "Dark" => System.Windows.ThemeMode.Dark,
                    _ => System.Windows.ThemeMode.System
                };
            }
        }

        private void Window_Closed(object sender, System.EventArgs e)
        {
            Settings.Default.Save();
        }
    }
}
