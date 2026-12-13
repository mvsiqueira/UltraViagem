using System.Globalization;
using System.Windows.Data;

namespace UltraViagem.App;

/// <summary>
/// Converte uma contagem em texto com singular/plural: <c>ConverterParameter="dica|dicas"</c> → "1 dica", "3 dicas".
/// Usado no cabeçalho dos grupos de dicas.
/// </summary>
public sealed class CountLabelConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = value is int n ? n : 0;
        var forms = (parameter as string ?? "item|itens").Split('|');
        var word = count == 1 || forms.Length == 1 ? forms[0] : forms[1];
        return $"{count} {word}";
    }

    public object ConvertBack(object value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
