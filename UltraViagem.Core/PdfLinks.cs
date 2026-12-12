using System.Text.RegularExpressions;

namespace UltraViagem.Core;

/// <summary>
/// Separa um texto livre em trechos de texto comum e endereços web (http/https), para os exportadores de PDF
/// (Windows e Android) e a tela do app Windows (<c>LinkText</c>) desenharem os endereços no estilo de link. Pontuação final colada ao endereço
/// (ex.: "veja https://site.com." ou "(https://site.com)") fica fora do link.
/// </summary>
public static partial class PdfLinks
{
    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    private const string TrailingPunctuation = ".,;:!?)]}>\"'";

    public static IEnumerable<(string Text, bool IsUrl)> Split(string? text)
    {
        if (string.IsNullOrEmpty(text)) yield break;

        var pos = 0;
        foreach (Match m in UrlRegex().Matches(text))
        {
            var url = m.Value.TrimEnd(TrailingPunctuation.ToCharArray());
            if (url.Length <= url.IndexOf("://", StringComparison.Ordinal) + 3) continue; // só o prefixo, sem endereço

            if (m.Index > pos) yield return (text[pos..m.Index], false);
            yield return (url, true);
            pos = m.Index + url.Length;
        }
        if (pos < text.Length) yield return (text[pos..], false);
    }
}
