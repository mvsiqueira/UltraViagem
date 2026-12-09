namespace UltraViagem.Android.Controls;

public static class EntryFocusExtensions
{
    /// <summary>
    /// Foca o campo e abre o teclado assim que ele aparece na tela. O pequeno atraso espera a animação de abertura
    /// da página modal; antes disso o Android ignora o pedido de teclado.
    /// </summary>
    public static void FocusWhenLoaded(this Entry entry)
    {
        entry.Loaded += OnLoaded;

        static void OnLoaded(object? sender, EventArgs e)
        {
            if (sender is not Entry entry) return;
            entry.Loaded -= OnLoaded;
            entry.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), async () =>
            {
                try
                {
                    if (!entry.IsLoaded) return;   // a página já foi fechada
                    entry.Focus();
                    await entry.ShowSoftInputAsync(CancellationToken.None);
                }
                catch { }
            });
        }
    }
}
