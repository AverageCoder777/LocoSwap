using System.Globalization;
using System.Windows.Data;

namespace LocoSwap.Converters;

[ValueConversion(typeof(VehicleExistance), typeof(string))]
public sealed class VehicleStatusToImageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null)
        {
            return string.Empty;
        }

        VehicleExistance status = (VehicleExistance)value;
        string image = status switch
        {
            VehicleExistance.Found => "BulletGreen.png",
            VehicleExistance.Replaced => "Replaced.png",
            VehicleExistance.MissingWithRule => "BulletYellow.png",
            VehicleExistance.Missing => throw new NotImplementedException(),
            _ => "BulletRed.png",
        };
        string uri = $"/LocoSwap;component/Resources/{image}";
        return uri;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}


[ValueConversion(typeof(ConsistVehicleExistance), typeof(string))]
public sealed class ConsistStatusToImageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null)
        {
            return string.Empty;
        }

        var status = (ConsistVehicleExistance)value;
        string image = status switch
        {
            ConsistVehicleExistance.Found => "BulletGreen.png",
            ConsistVehicleExistance.FullyReplaced => "ReplacedGreen.png",
            ConsistVehicleExistance.PartiallyReplaced => "ReplacedRed.png",
            ConsistVehicleExistance.MissingWithRulesPartiallyReplaced => "ReplacedYellow.png",
            ConsistVehicleExistance.MissingWithRules => "BulletYellow.png",
            _ => "BulletRed.png",
        };
        string uri = $"/LocoSwap;component/Resources/{image}";
        return uri;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}

[ValueConversion(typeof(ScenarioVehicleExistance), typeof(string))]
public sealed class ScenarioStatusToImageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null) return string.Empty;
        var status = (ScenarioVehicleExistance)value;
        string image = status switch
        {
            ScenarioVehicleExistance.AllFound => "BulletGreen.png",
            ScenarioVehicleExistance.MissingWithRules => "BulletYellow.png",
            _ => "BulletRed.png",
        };
        string uri = $"/LocoSwap;component/Resources/{image}";
        return uri;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
