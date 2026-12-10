using System.Collections.ObjectModel;
using System.Windows;

namespace LocoSwap;

public partial class AllVehiclesWindow : Window
{
    internal sealed class VehiclesViewModel : ModelBase
    {
        public ObservableCollection<ScenarioVehicle> Vehicles { get; set; } = [];
    }

    private readonly VehiclesViewModel ViewModel;

    internal AllVehiclesWindow(List<ScenarioVehicle> _vehicles)
    {
        InitializeComponent();

        ViewModel = new VehiclesViewModel
        {
            Vehicles = [with(_vehicles)]
        };

        DataContext = ViewModel;
    }
}
