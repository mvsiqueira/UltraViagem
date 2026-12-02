using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace UltraViagem.App;

public partial class App : System.Windows.Application
{
    // Campo que está recebendo o foco por clique do mouse (não deve selecionar tudo).
    private static System.Windows.Controls.TextBox? _focusByClick;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Selecionar o conteúdo ao focar (todos os campos de texto editáveis, de uma ou várias linhas):
        // vale para o foco por Tab ou definido pelo código (ex.: ao abrir a edição de um card), para que
        // digitar substitua o valor. O foco por clique não seleciona: o clique posiciona o cursor normalmente.
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.TextBox), UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler(TextBox_PreviewMouseLeftButtonDown), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(System.Windows.Controls.TextBox), UIElement.GotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(TextBox_GotKeyboardFocus));
        // Clique que não chegou a dar foco ao campo não pode "contaminar" um foco posterior por Tab
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler((_, _) => _focusByClick = null), handledEventsToo: true);
    }

    private static void TextBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox tb && !tb.IsKeyboardFocusWithin)
            _focusByClick = tb;
    }

    private static void TextBox_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox tb) return;

        var byClick = ReferenceEquals(_focusByClick, tb);
        _focusByClick = null;
        if (byClick || tb.IsReadOnly || !tb.IsEnabled) return;

        // Depois dos demais tratadores de foco (que podem reescrever o texto, ex.: valores formatados)
        tb.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (tb.IsKeyboardFocusWithin) tb.SelectAll();
        });
    }

    private void TextBox_TripleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 3 && sender is System.Windows.Controls.TextBox tb)
        {
            tb.SelectAll();
            e.Handled = true;
        }
    }
}
