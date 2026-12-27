using System.Globalization;
using System.Windows.Data;

namespace NordCore.App;

/// <summary>Zeigt Text in Großbuchstaben wie Skyrims Menüs. Der eigentliche Text bleibt unverändert.</summary>
public sealed class UpperCase : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string text ? text.ToUpper(CultureInfo.CurrentCulture) : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
