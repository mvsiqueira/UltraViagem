using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using UltraViagem.Core;

namespace UltraViagem.App;

/// <summary>
/// Propriedade anexada para TextBlock: <c>local:LinkText.Text="{Binding Notes}"</c> mostra o texto com os
/// endereços web (http/https) como links clicáveis, no mesmo estilo do link das Dicas, que abrem no navegador padrão.
/// A separação texto/endereço é a mesma do PDF (<see cref="PdfLinks.Split"/>).
/// </summary>
public static class LinkText
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(LinkText), new PropertyMetadata(null, OnTextChanged));

    public static string? GetText(DependencyObject element) => (string?)element.GetValue(TextProperty);
    public static void SetText(DependencyObject element, string? value) => element.SetValue(TextProperty, value);

    // Mesmo estilo do link das Dicas (LinkButton): cor de destaque, sem sublinhado, mão no cursor e
    // mais claro ao passar o mouse (lá o conteúdo fica com opacidade 0.78; aqui, a cor equivalente sobre fundo claro).
    private static readonly Lazy<Style> LinkStyle = new(CreateLinkStyle);

    private static Style CreateLinkStyle()
    {
        var accent = System.Windows.Application.Current?.TryFindResource("AccentBrush") as System.Windows.Media.Brush
                     ?? Frozen(0x0F, 0x76, 0x6E);
        var style = new Style(typeof(Hyperlink));
        style.Setters.Add(new Setter(TextElement.ForegroundProperty, accent));
        style.Setters.Add(new Setter(Inline.TextDecorationsProperty, null));
        style.Setters.Add(new Setter(FrameworkContentElement.CursorProperty, System.Windows.Input.Cursors.Hand));
        var hover = new Trigger { Property = ContentElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(TextElement.ForegroundProperty, Frozen(0x44, 0x94, 0x8E))); // destaque a 78% sobre branco
        style.Triggers.Add(hover);
        style.Seal();
        return style;
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock textBlock) return;

        textBlock.Inlines.Clear();
        foreach (var (part, isUrl) in PdfLinks.Split(e.NewValue as string))
        {
            if (!isUrl || !Uri.TryCreate(part, UriKind.Absolute, out var uri))
            {
                textBlock.Inlines.Add(new Run(part));
                continue;
            }

            var link = new Hyperlink(new Run(part))
            {
                NavigateUri = uri,
                Style = LinkStyle.Value,
                ToolTip = "Abrir link"
            };
            link.RequestNavigate += Link_RequestNavigate;
            textBlock.Inlines.Add(link);
        }
    }

    private static void Link_RequestNavigate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Não foi possível abrir o link:\n{ex.Message}", "Erro",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        e.Handled = true;
    }
}
