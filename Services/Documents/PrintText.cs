using System.Text.RegularExpressions;

namespace KarakusAluminyum.Web.Services.Documents;

// Basılan belgelerde adresin birlikte okunması gereken parçaları satır sonunda ayrılmasın:
// "No: 3", "Kat: 2", "6252 Sk." gibi ifadelerde boşluk bölünmez boşlukla değiştirilir.
public static partial class PrintText
{
    private const char Nbsp = ' ';

    [GeneratedRegex(@"\b(No|Kat|Daire|D|K)\s*:\s*(?=\S)", RegexOptions.IgnoreCase)]
    private static partial Regex LabelRegex();

    [GeneratedRegex(@"(\d+)\s+(Sk\.?|Sok\.?|Sokak|Cad\.?|Cadde|Bulv?\.?|Blv\.?)(?=\s|,|$)", RegexOptions.IgnoreCase)]
    private static partial Regex StreetRegex();

    public static string Address(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var result = LabelRegex().Replace(text.Trim(), m => m.Groups[1].Value + ":" + Nbsp);
        return StreetRegex().Replace(result, m => m.Groups[1].Value + Nbsp + m.Groups[2].Value);
    }
}
