using System.Diagnostics;
using System.Collections;
using System.Windows.Media.Animation;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UltraViagem.Core;
using Forms = System.Windows.Forms;

namespace UltraViagem.App;

public partial class MainWindow : Window
{
    private readonly AppViewModel _viewModel = new();
    private readonly HttpClient _httpClient = new();
    private readonly DispatcherTimer _expensesSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(450) };

    // Viagens (por pasta) cuja última gravação falhou porque o trip.json estava ocupado. Ficam na memória e são
    // regravadas pelo timer, mesmo que outra viagem seja aberta nesse meio-tempo.
    private const string UnsavedMessage = "ALTERAÇÕES NÃO SALVAS: o trip.json está ocupado ou inacessível. Tentando de novo…";
    private readonly Dictionary<string, Trip> _unsavedTrips = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _unsavedTripsTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private TripRepository? _repository;
    private readonly Dictionary<LinkEditorViewModel, (string Title, string Url, string Category)> _tipEditSnapshots = [];
    private readonly Dictionary<AttachmentEditorViewModel, (string File, string Category)> _attachmentEditSnapshots = [];
    private readonly Dictionary<ExpenseEditorViewModel, ExpenseItem> _expenseEditSnapshots = [];
    private readonly HashSet<ExpenseEditorViewModel> _newExpenseEdits = [];
    private readonly Dictionary<TaskEditorViewModel, TaskItem> _taskEditSnapshots = [];
    private readonly HashSet<TaskEditorViewModel> _newTaskEdits = [];
    private LocalSettings _settings = new();
    private System.Windows.Point _attachmentDragStartPoint;
    private DependencyObject? _attachmentDragSource;
    private bool _pendingAttachmentDragIsGroup;
    private System.Windows.Point _taskDragStartPoint;
    private DependencyObject? _taskDragSource;
    private bool _pendingTaskDragIsGroup;
    private System.Windows.Point _tipDragStartPoint;
    private DependencyObject? _tipDragSource;
    private bool _pendingTipDragIsGroup;
    private System.Windows.Point _expenseDragStartPoint;
    private DependencyObject? _expenseDragSource;
    private bool _pendingExpenseDragIsGroup;
    private bool _isLoadingTrip;
    private bool _isSavingTasks;
    private bool _isSavingTips;
    private bool _isSavingAttachments;

    // Itinerary drag state
    private ItineraryActivityViewModel? _draggingActivity;
    private ItineraryActivityViewModel? _resizingActivity;
    private bool _resizingLeft;
    private ItineraryDayViewModel? _activitySourceDay;
    private ItineraryDayViewModel? _activityDragTargetDay;
    private BankRowViewModel? _activitySourceBankRow;
    private BankRowViewModel? _activityDragTargetBankRow;
    private System.Windows.Point _activityDragOriginPoint;
    private double _activityDragGrabOffset; // pixels from block left edge where grab occurred
    private int _activityOriginSlot;
    private int _activityOriginDuration;
    private bool _activityDragMoved;
    private bool _activityDragStarted;                     // passou do limiar de arrasto
    private ItineraryActivityViewModel? _activityCopyLeftBehind; // arrasto com Ctrl: cópia deixada na posição de origem
    private int _activityDownSlot;                         // slot do bloco no início do arrasto
    private ItineraryDayViewModel? _activityCurrentDay;     // container visual atual durante drag
    private BankRowViewModel? _activityCurrentBankRow;

    private static readonly HashSet<string> _windowsReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };
    private bool _isSavingExpenses;
    private bool _typeComboOpen;

    public MainWindow()
    {
        InitializeComponent();
        _settings = LocalSettings.Load();
        RestoreWindowPlacement(_settings);
        DataContext = _viewModel;
        _viewModel.TasksChanged += ViewModel_TasksChanged;
        _viewModel.TipsChanged += ViewModel_TipsChanged;
        _viewModel.AttachmentsChanged += ViewModel_AttachmentsChanged;
        _viewModel.ExpensesChanged += ViewModel_ExpensesChanged;
        _viewModel.ItineraryChanged += ViewModel_ItineraryChanged;
        _expensesSaveTimer.Tick += ExpensesSaveTimer_Tick;
        _unsavedTripsTimer.Tick += UnsavedTripsTimer_Tick;
        Closing += MainWindow_Closing;

        LoadRepository(_settings.RepositoryPath ?? FindWorkspaceRoot());
        ShowOverview();

        if (_settings.IsSidebarCollapsed)
        {
            _viewModel.IsSidebarExpanded = false;
            SidebarBorder.Width = 68.0;
            RepoExpandedPanel.Visibility = Visibility.Collapsed;
            RepoCollapsedButton.Visibility = Visibility.Visible;
            LogoButton.Padding = new Thickness(0);
            LogoButton.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center;
        }
    }

    private void SelectRepository_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Selecione a pasta raiz do UltraViagem",
            InitialDirectory = Directory.Exists(_viewModel.RootPath) ? _viewModel.RootPath : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            UseDescriptionForTitle = true
        };

        if (dialog.ShowDialog() != Forms.DialogResult.OK)
        {
            return;
        }

        LoadRepository(dialog.SelectedPath);
        _settings.RepositoryPath = dialog.SelectedPath;
        LocalSettings.Save(_settings);
    }

    /// <summary>Grava a viagem atual e mostra <paramref name="message"/>, ou o aviso de que ainda não foi salva.</summary>
    private bool SaveCurrentTrip(string message)
    {
        var saved = SaveTripOrQueue(_viewModel.CurrentTrip!, _viewModel.TripPath);
        _viewModel.StatusMessage = saved ? message : UnsavedMessage;
        return saved;
    }

    /// <summary>Grava a viagem; se o arquivo estiver ocupado, guarda-a para o timer regravar.</summary>
    private bool SaveTripOrQueue(Trip trip, string folderPath)
    {
        // Já pendente: uma tentativa só, para não travar a tela a cada nova edição (o timer continua tentando)
        var alreadyPending = _unsavedTrips.ContainsKey(folderPath);
        var saved = alreadyPending
            ? _repository!.TrySaveTrip(trip, folderPath, attempts: 1)
            : _repository!.TrySaveTrip(trip, folderPath);
        if (saved)
        {
            _unsavedTrips.Remove(folderPath);
        }
        else
        {
            _unsavedTrips[folderPath] = trip;
            _unsavedTripsTimer.Start();
        }
        return saved;
    }

    private void UnsavedTripsTimer_Tick(object? sender, EventArgs e)
    {
        var hadUnsaved = _unsavedTrips.Count > 0;
        if (!RetryUnsavedTrips())
        {
            _viewModel.StatusMessage = UnsavedMessage;
            return;
        }

        _unsavedTripsTimer.Stop();
        if (hadUnsaved) _viewModel.StatusMessage = $"Alterações pendentes salvas às {DateTime.Now:HH:mm}.";
    }

    /// <summary>Tenta regravar as viagens pendentes. Devolve true se não sobrou nenhuma.</summary>
    private bool RetryUnsavedTrips()
    {
        foreach (var (folderPath, trip) in _unsavedTrips.ToList())
        {
            SaveTripOrQueue(trip, folderPath);
        }
        return _unsavedTrips.Count == 0;
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!RetryUnsavedTrips())
        {
            var titles = string.Join(", ", _unsavedTrips.Values.Select(trip => $"\"{trip.Title}\""));
            var answer = System.Windows.MessageBox.Show(
                $"As últimas alterações de {titles} ainda não foram salvas: o trip.json está ocupado ou inacessível.\n\nFechar mesmo assim e perder essas alterações?",
                "Alterações não salvas",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            // Podem ter sido salvas pelo timer enquanto a pergunta estava aberta
            if (answer != MessageBoxResult.Yes && _unsavedTrips.Count > 0)
            {
                e.Cancel = true;
                return;
            }
        }

        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        _settings.WindowLeft = bounds.Left;
        _settings.WindowTop = bounds.Top;
        _settings.WindowWidth = bounds.Width;
        _settings.WindowHeight = bounds.Height;
        _settings.WindowState = WindowState == WindowState.Maximized ? nameof(WindowState.Maximized) : nameof(WindowState.Normal);
        LocalSettings.Save(_settings);
    }

    private void RestoreWindowPlacement(LocalSettings settings)
    {
        if (settings.WindowLeft is not { } left ||
            settings.WindowTop is not { } top ||
            settings.WindowWidth is not { } width ||
            settings.WindowHeight is not { } height)
        {
            return;
        }

        width = Math.Max(width, MinWidth);
        height = Math.Max(height, MinHeight);
        if (!IsWindowPlacementVisible(left, top, width, height))
        {
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = left;
        Top = top;
        Width = width;
        Height = height;

        if (string.Equals(settings.WindowState, nameof(WindowState.Maximized), StringComparison.Ordinal))
        {
            WindowState = WindowState.Maximized;
        }
    }

    private static bool IsWindowPlacementVisible(double left, double top, double width, double height)
    {
        var windowBounds = new System.Drawing.Rectangle(
            (int)Math.Round(left),
            (int)Math.Round(top),
            (int)Math.Round(Math.Max(width, 1)),
            (int)Math.Round(Math.Max(height, 1)));

        return Forms.Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(windowBounds));
    }

    private void ShowAbout_Click(object sender, RoutedEventArgs e)
    {
        var window = new AboutWindow { Owner = this };
        window.ShowDialog();
    }

    private void OpenTripSelection_Click(object sender, RoutedEventArgs e)
    {
        if (_repository is null)
        {
            return;
        }

        var window = new TripSelectionWindow(_viewModel.TripSelectionItems.ToList()) { Owner = this };
        window.FavoriteChanged += (_, item) =>
        {
            // Não gravou: a estrela volta ao estado anterior (a janela se redesenha depois deste evento)
            if (!SetFavorite(item.Id, item.IsFavorite)) item.IsFavorite = !item.IsFavorite;
        };
        if (window.ShowDialog() != true)
        {
            return;
        }

        if (window.CreateNewTripRequested)
        {
            CreateNewTrip();
            return;
        }

        if (!string.IsNullOrWhiteSpace(window.SelectedTripId))
        {
            LoadTrip(window.SelectedTripId);
        }
    }

    private void OpenTripFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!Directory.Exists(_viewModel.TripPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = _viewModel.TripPath,
            UseShellExecute = true
        });
    }

    private void OpenRepositoryFolder_Click(object sender, RoutedEventArgs e)
    {
        if (!Directory.Exists(_viewModel.RootPath))
        {
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = _viewModel.RootPath,
            UseShellExecute = true
        });
    }

    private void NewTrip_Click(object sender, RoutedEventArgs e)
    {
        CreateNewTrip();
    }

    private void CreateNewTrip()
    {
        if (_repository is null)
        {
            return;
        }

        var draft = new TripDetailsDraft
        {
            Title = "Nova Viagem",
            StartDate = DateTime.Today.ToString("yyyy-MM-dd"),
            EndDate = DateTime.Today.AddDays(7).ToString("yyyy-MM-dd"),
            People = 1,
            BaseCurrency = "BRL"
        };

        var window = new TripDetailsWindow(draft, "Nova Viagem") { Owner = this };
        if (window.ShowDialog() != true)
        {
            return;
        }

        var id = CreateUniqueTripId(window.Draft.Title, window.Draft.StartDate);
        var defaultVersion = new ItineraryVersion { Id = $"v-{Guid.NewGuid():N}", Name = "Versão 1" };
        var trip = new Trip { Id = id, ActiveVersionId = defaultVersion.Id, ItineraryVersions = [defaultVersion] };
        ApplyDraftToTrip(window.Draft, trip);
        if (!_repository.TrySaveTrip(trip, Path.Combine(_repository.RootPath, id)))
        {
            System.Windows.MessageBox.Show("Não foi possível gravar a nova viagem: a pasta de viagens está ocupada ou inacessível. Tente de novo.", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        AddRecentTrip(id);
        RefreshTrips(id);
        _viewModel.StatusMessage = $"Viagem {trip.Title} criada.";
    }

    private void EditTrip_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentTrip is null)
        {
            return;
        }

        PopulateTripDetailsPanel();
        ShowTripDetails();
    }

    private void DeleteTrip_Click(object sender, RoutedEventArgs e)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            return;
        }

        var trip = _viewModel.CurrentTrip;
        var result = System.Windows.MessageBox.Show(
            $"Excluir permanentemente a viagem \"{trip.Title}\"?\n\nTodos os arquivos da pasta serão removidos. Essa ação não pode ser desfeita.",
            "Excluir Viagem",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        var folderName = _viewModel.SelectedTripId!;
        var tripPath = _viewModel.TripPath;

        try
        {
            Directory.Delete(tripPath, recursive: true);
        }
        catch (IOException ex)
        {
            System.Windows.MessageBox.Show($"Erro ao excluir a viagem:\n{ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }
        catch (UnauthorizedAccessException ex)
        {
            System.Windows.MessageBox.Show($"Sem permissão para excluir a viagem:\n{ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        // Uma gravação pendente recriaria a pasta excluída
        _unsavedTrips.Remove(tripPath);

        _repository.TryUpdateConfig(config =>
        {
            config.RecentTrips.Remove(folderName);
            config.FavoriteTrips.Remove(folderName);
        });

        var nextTripId = _repository.GetTripIds().FirstOrDefault() ?? "";
        ShowOverview();
        RefreshTrips(nextTripId);
        _viewModel.StatusMessage = $"Viagem \"{trip.Title}\" excluída.";
    }

    private void CopyTrip_Click(object sender, RoutedEventArgs e)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            return;
        }

        var source = _viewModel.CurrentTrip;
        var draft = new TripDetailsDraft
        {
            Title = $"Cópia de {source.Title}",
            StartDate = source.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            EndDate = source.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            People = source.People,
            BaseCurrency = source.BaseCurrency,
            MyMapsUrl = source.MyMapsUrl
        };

        var window = new TripDetailsWindow(draft, "Copiar Viagem") { Owner = this };
        if (window.ShowDialog() != true)
        {
            return;
        }

        var newId = CreateUniqueTripId(window.Draft.Title, window.Draft.StartDate);

        // A cópia parte dos arquivos da pasta: com edições ainda não gravadas, ela sairia desatualizada
        if (_unsavedTrips.ContainsKey(_viewModel.TripPath) && !SaveCurrentTrip(""))
        {
            System.Windows.MessageBox.Show("A viagem tem alterações ainda não salvas porque o trip.json está ocupado. Tente copiar de novo em instantes.", "Copiar Viagem", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            _repository.CopyTripFolder(_viewModel.TripPath, newId);
        }
        catch (IOException ex)
        {
            System.Windows.MessageBox.Show($"Erro ao copiar a pasta da viagem:\n{ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var copiedTrip = _repository.LoadTrip(newId);
        if (copiedTrip is null)
        {
            // Não segue com uma viagem vazia: ela seria gravada por cima do trip.json copiado
            System.Windows.MessageBox.Show($"A pasta foi copiada para \"{newId}\", mas o trip.json dela está ocupado ou ilegível. A cópia ficou com o nome e as datas da viagem original.", "Copiar Viagem", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        copiedTrip.Id = newId;
        ApplyDraftToTrip(window.Draft, copiedTrip);
        SaveTripOrQueue(copiedTrip, Path.Combine(_repository.RootPath, newId));

        AddRecentTrip(newId);
        RefreshTrips(newId);
        _viewModel.StatusMessage = $"Viagem copiada como \"{copiedTrip.Title}\".";
    }

    private void SaveTripDetails_Click(object sender, RoutedEventArgs e)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            return;
        }

        var draft = BuildTripDetailsDraft();
        if (!ValidateTripDetailsDraft(draft))
        {
            return;
        }

        ApplyDraftToTrip(draft, _viewModel.CurrentTrip);
        _viewModel.CurrentTrip.ShowItineraryGrid = TripDetailsGridCheckBox.IsChecked == true;
        // Se não gravar, LoadTrip recarrega a versão pendente da memória, não a antiga do arquivo
        var saved = SaveCurrentTrip("");
        LoadTrip(_viewModel.SelectedTripId);
        PopulateTripDetailsPanel();
        ShowTripDetails();
        _viewModel.StatusMessage = saved ? $"Viagem {draft.Title} atualizada." : UnsavedMessage;
    }

    // RenameTripFolder removido: a pasta pode ser renomeada livremente no Explorer;
    // o app resolve os arquivos pelo diretório do trip.json, não pelo trip.Id.

    private void ToggleCurrentTripFavorite_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentTrip is null)
        {
            return;
        }

        SetFavorite(_viewModel.SelectedTripId!, !_viewModel.IsCurrentTripFavorite);
    }

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e) => ToggleSidebar();

    private void ToggleSidebar()
    {
        var isExpanding = !_viewModel.IsSidebarExpanded;
        var targetWidth = isExpanding ? 220.0 : 68.0;

        if (!isExpanding)
        {
            _viewModel.IsSidebarExpanded = false;
            RepoExpandedPanel.Visibility = Visibility.Collapsed;
            RepoCollapsedButton.Visibility = Visibility.Visible;
            LogoButton.Padding = new Thickness(0);
            LogoButton.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center;
        }

        var animation = new DoubleAnimation
        {
            To = targetWidth,
            Duration = TimeSpan.FromMilliseconds(200),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };

        if (isExpanding)
        {
            animation.Completed += (_, _) =>
            {
                _viewModel.IsSidebarExpanded = true;
                RepoExpandedPanel.Visibility = Visibility.Visible;
                RepoCollapsedButton.Visibility = Visibility.Collapsed;
                LogoButton.Padding = new Thickness(14, 0, 14, 0);
                LogoButton.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Left;
            };
        }

        SidebarBorder.BeginAnimation(FrameworkElement.WidthProperty, animation);

        _settings.IsSidebarCollapsed = !isExpanding;
        LocalSettings.Save(_settings);
    }

    private void ShowOverview_Click(object sender, RoutedEventArgs e)
    {
        ShowOverview();
    }

    private void ShowTasks_Click(object sender, RoutedEventArgs e)        => ShowTasks();
    private void ShowTasks_Header_Click(object sender, MouseButtonEventArgs e)  => ShowTasks();

    private void ShowBudget_Click(object sender, RoutedEventArgs e)        => ShowBudget();
    private void ShowBudget_Header_Click(object sender, MouseButtonEventArgs e) => ShowBudget();

    private void ShowItinerary_Click(object sender, RoutedEventArgs e)         => ShowItinerary();
    private void ShowItinerary_Header_Click(object sender, MouseButtonEventArgs e) => ShowItinerary();

    private void OverviewItinerary_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv && e.Delta != 0)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private void OverviewDayCard_Click(object sender, MouseButtonEventArgs e)
    {
        ShowItinerary();
    }

    private void ReloadCoverImage_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ItineraryDayViewModel day)
            _ = day.ReloadCoverImageAsync();
        e.Handled = true; // impede o card click de propagar
    }

    // Largura de um item de card: círculo(28) + margem-esq(8) + card(210) + margem-dir(12) = 258
    private const double OverviewCardStep = 258;

    private void OverviewPrev_Click(object sender, RoutedEventArgs e)
    {
        OverviewItineraryScroll.ScrollToHorizontalOffset(
            Math.Max(0, OverviewItineraryScroll.HorizontalOffset - OverviewCardStep));
    }

    private void OverviewNext_Click(object sender, RoutedEventArgs e)
    {
        OverviewItineraryScroll.ScrollToHorizontalOffset(
            OverviewItineraryScroll.HorizontalOffset + OverviewCardStep);
    }

    private void ExpenseGroupsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _expenseDragStartPoint = e.GetPosition(null);
        _expenseDragSource = e.OriginalSource as DependencyObject;
        _pendingExpenseDragIsGroup = FindAncestorWithTag(_expenseDragSource, "GroupHeader") is not null;
    }

    private void ExpenseGroupsList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPos = e.GetPosition(null);
        if (Math.Abs(currentPos.X - _expenseDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPos.Y - _expenseDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (_pendingExpenseDragIsGroup)
        {
            var group = FindExpenseCategoryGroup(_expenseDragSource);
            if (group is not null)
            {
                System.Windows.DragDrop.DoDragDrop(ExpenseGroupsList, group, System.Windows.DragDropEffects.Move);
            }
        }
        else if (_viewModel.SelectedExpense is { IsEditing: false })
        {
            System.Windows.DragDrop.DoDragDrop(ExpenseGroupsList, _viewModel.SelectedExpense, System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Copy);
        }
    }

    private void ExpenseGroupsList_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(ExpenseCategoryGroupViewModel)))
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else if (e.Data.GetDataPresent(typeof(ExpenseEditorViewModel)))
        {
            e.Effects = FindExpenseCategoryGroup(e.OriginalSource as DependencyObject) is not null
                ? MoveOrCopyEffect(e)
                : System.Windows.DragDropEffects.None;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void ExpenseGroupsList_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(ExpenseCategoryGroupViewModel)))
        {
            var group = e.Data.GetData(typeof(ExpenseCategoryGroupViewModel)) as ExpenseCategoryGroupViewModel;
            var targetGroup = FindExpenseCategoryGroup(e.OriginalSource as DependencyObject);
            if (group is not null && targetGroup is not null)
            {
                _viewModel.MoveExpenseGroup(group, targetGroup);
            }

            e.Handled = true;
            return;
        }

        if (e.Data.GetDataPresent(typeof(ExpenseEditorViewModel)))
        {
            var expense = e.Data.GetData(typeof(ExpenseEditorViewModel)) as ExpenseEditorViewModel;
            var targetExpense = FindExpenseEditorViewModel(e.OriginalSource as DependencyObject);
            var dropGroup = FindExpenseCategoryGroup(e.OriginalSource as DependencyObject);
            var expenseSourceGroup = _viewModel.ExpenseGroups.FirstOrDefault(g => g.Items.Contains(expense));
            if (expense is not null && dropGroup is not null && expenseSourceGroup is not null &&
                !ReferenceEquals(expenseSourceGroup, dropGroup))
            {
                // Solto em outra categoria (num cartão, no cabeçalho ou no espaço do grupo): muda a categoria do gasto.
                var copy = IsCopyDrag(e);
                if (_viewModel.MoveExpenseToGroup(expense, dropGroup, targetExpense, copy) is not null)
                {
                    SaveExpensesInternal(copy
                        ? $"Gasto copiado para \"{dropGroup.Name}\" e salvo."
                        : $"Gasto movido para \"{dropGroup.Name}\" e salvo.");
                }
            }
            else if (expense is not null && targetExpense is not null)
            {
                var sourceGroup = expenseSourceGroup;
                var targetGroup = _viewModel.ExpenseGroups.FirstOrDefault(g => g.Items.Contains(targetExpense));
                if (sourceGroup is not null && ReferenceEquals(sourceGroup, targetGroup))
                {
                    if (IsCopyDrag(e))
                    {
                        _viewModel.CopyExpense(expense, targetExpense);
                        SaveExpensesInternal("Gasto copiado e salvo.");
                    }
                    else
                    {
                        _viewModel.MoveExpense(expense, targetExpense);
                    }
                }
            }

            e.Handled = true;
        }
    }

    // Arrasto com Ctrl pressionado copia o item em vez de movê-lo (tarefas, dicas, gastos).
    // O efeito Copy faz o Windows mostrar o "+" no cursor.
    private static bool IsCopyDrag(System.Windows.DragEventArgs e) =>
        e.KeyStates.HasFlag(System.Windows.DragDropKeyStates.ControlKey)
        && e.AllowedEffects.HasFlag(System.Windows.DragDropEffects.Copy);

    private static System.Windows.DragDropEffects MoveOrCopyEffect(System.Windows.DragEventArgs e) =>
        IsCopyDrag(e) ? System.Windows.DragDropEffects.Copy : System.Windows.DragDropEffects.Move;

    /// <summary>
    /// Pai de um elemento ao subir a árvore a partir do alvo de um clique ou arrasto. Clicar no texto de uma nota
    /// com link (<see cref="LinkText"/>) tem como alvo um Run ou Hyperlink, que não são Visual: o
    /// VisualTreeHelper lança exceção para eles (o app fechava). Para esses, sobe pela árvore lógica até o
    /// TextBlock, e dali segue pela árvore visual.
    /// </summary>
    private static DependencyObject? ParentOf(DependencyObject current) => current switch
    {
        System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D => System.Windows.Media.VisualTreeHelper.GetParent(current),
        FrameworkContentElement content => content.Parent,
        _ => LogicalTreeHelper.GetParent(current),
    };

    private static ExpenseCategoryGroupViewModel? FindExpenseCategoryGroup(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is ContentPresenter { DataContext: ExpenseCategoryGroupViewModel group })
            {
                return group;
            }

            current = ParentOf(current);
        }

        return null;
    }

    private static ExpenseEditorViewModel? FindExpenseEditorViewModel(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is ContentPresenter { DataContext: ExpenseEditorViewModel expense })
            {
                return expense;
            }

            current = ParentOf(current);
        }

        return null;
    }

    private static FrameworkElement? FindAncestorWithTag(DependencyObject? current, string tag)
    {
        while (current is not null)
        {
            if (current is FrameworkElement fe && string.Equals(fe.Tag as string, tag, StringComparison.Ordinal))
            {
                return fe;
            }

            current = ParentOf(current);
        }

        return null;
    }

    private void AddExpense_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddExpense();
        SaveExpensesInternal("Novo gasto salvo automaticamente.");
        if (_viewModel.SelectedExpense is not null)
        {
            _newExpenseEdits.Add(_viewModel.SelectedExpense);
        }
        BeginExpenseEdit(_viewModel.SelectedExpense);
    }

    private void DeleteExpense_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            _viewModel.SelectedExpense = expense;
        }

        _viewModel.DeleteSelectedExpense();
        SaveExpensesInternal("Gasto removido e salvo.");
    }

    private void SelectExpenseCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            _viewModel.SelectedExpense = expense;
        }
    }

    private void SelectExpenseCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            return;
        }

        _viewModel.SelectedExpense = expense;
        if (e.ClickCount == 2)
        {
            if (expense.IsEditing)
            {
                RejectExpenseEdit(expense);
            }
            else
            {
                BeginExpenseEdit(expense);
            }

            e.Handled = true;
        }
    }

    private void EditExpense_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            _viewModel.SelectedExpense = expense;
        }

        BeginExpenseEdit(_viewModel.SelectedExpense);
    }

    private void CompleteExpenseEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            CompleteExpenseEdit(expense);
        }
    }

    private void RejectExpenseEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            return;
        }

        RejectExpenseEdit(expense);
    }

    private void ExpenseEditView_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            CompleteExpenseEdit(expense);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            RejectExpenseEdit(expense);
            e.Handled = true;
        }
    }

    // Clique no status "A pagar"/"Falta X" do card: quita o gasto e salva, com "Desfazer" na barra de status.
    private void SettleExpense_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ExpenseEditorViewModel expense } || !expense.CanSettle)
        {
            return;
        }

        _viewModel.SelectedExpense = expense;
        if (expense.IsEditing)
        {
            // Em edição, só preenche o campo; grava ao aceitar a edição, como os demais campos.
            expense.Settle();
            return;
        }

        var previousPaid = expense.PaidAmount;
        expense.Settle();
        SaveExpensesInternal("");
        _viewModel.SetStatusWithUndo($"\"{expense.Title}\" quitado ({expense.SubtotalBaseLabel}).", () =>
        {
            expense.PaidAmount = previousPaid;
            SaveExpensesInternal($"Quitação de \"{expense.Title}\" desfeita.");
        });
    }

    // Botão "Quitar" do editor: preenche o valor pago com o total; grava ao aceitar a edição.
    private void SettleExpenseInEditor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExpenseEditorViewModel expense } && expense.CanSettle)
        {
            expense.Settle();
        }
    }

    private void StatusUndo_Click(object sender, RoutedEventArgs e) => _viewModel.RunStatusUndo();

    private void OpenExpenseLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ExpenseEditorViewModel expense })
        {
            _viewModel.SelectedExpense = expense;
            OpenUrl(expense.Link, "Este gasto não tem link cadastrado.");
        }
    }

    private void SaveExpenses_Click(object sender, RoutedEventArgs e)
    {
        AddCurrencyErrorText.Visibility = Visibility.Collapsed;
        SaveExpensesInternal($"Gastos salvos em {DateTime.Now:HH:mm}.");
    }

    private void BeginExpenseEdit(ExpenseEditorViewModel? expense)
    {
        if (expense is null)
        {
            _viewModel.StatusMessage = "Selecione um gasto para editar.";
            return;
        }

        foreach (var item in _viewModel.Expenses)
        {
            item.IsEditing = ReferenceEquals(item, expense);
        }

        if (!_expenseEditSnapshots.ContainsKey(expense))
        {
            _expenseEditSnapshots[expense] = expense.ToExpenseItem();
        }

        _viewModel.SelectedExpense = expense;
        ScrollExpenseIntoView(expense);
        FocusEditTitle();
    }

    // Rola a lista de gastos o mínimo necessário para o cartão (já expandido em edição) ficar inteiro visível.
    // Roda depois do layout, quando a altura do formulário de edição já é conhecida.
    private void ScrollExpenseIntoView(ExpenseEditorViewModel expense)
    {
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            var card = FindExpenseCard(ExpenseGroupsList, expense);
            if (card is null || !card.IsVisible) return;
            // margem extra embaixo para o cartão não colar na borda da área visível
            card.BringIntoView(new Rect(0, 0, card.ActualWidth, card.ActualHeight + 8));
        });
    }

    private static FrameworkElement? FindExpenseCard(DependencyObject parent, ExpenseEditorViewModel expense)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ContentPresenter { Content: ExpenseEditorViewModel vm } presenter && ReferenceEquals(vm, expense))
            {
                return presenter;
            }

            var nested = FindExpenseCard(child, expense);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private void CompleteExpenseEdit(ExpenseEditorViewModel expense)
    {
        // Os campos numéricos (preço, taxas, cotação, valor pago) só gravam no ViewModel ao perder o foco
        // (para não reformatar enquanto se digita). Ao aceitar com Enter o campo ainda está focado:
        // grava o que foi digitado antes de fechar a edição.
        CommitFocusedTextBox();
        expense.IsEditing = false;
        _viewModel.SelectedExpense = expense;
        _expenseEditSnapshots.Remove(expense);
        _newExpenseEdits.Remove(expense);
        _viewModel.RefreshBudget();
        SaveExpensesInternal($"Gasto salvo em {DateTime.Now:HH:mm}.");
    }

    /// <summary>Envia ao ViewModel o texto do campo focado cujo binding só atualiza ao perder o foco.</summary>
    private static void CommitFocusedTextBox()
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox tb)
            tb.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
    }

    private void RejectExpenseEdit(ExpenseEditorViewModel expense)
    {
        // Descarta o texto ainda não gravado do campo focado (binding por LostFocus): sem isso, ao fechar a
        // edição o campo perde o foco e grava o valor digitado por cima do valor restaurado.
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox focused)
            focused.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateTarget();

        if (_newExpenseEdits.Remove(expense))
        {
            _viewModel.SelectedExpense = expense;
            _expenseEditSnapshots.Remove(expense);
            _viewModel.DeleteSelectedExpense();
            SaveExpensesInternal("Novo gasto descartado.");
            return;
        }

        if (_expenseEditSnapshots.Remove(expense, out var snapshot))
        {
            RestoreExpense(expense, snapshot);
        }

        expense.IsEditing = false;
        _viewModel.SelectedExpense = expense;
        _viewModel.RefreshBudget();
        SaveExpensesInternal("Edição descartada.");
    }

    private static void RestoreExpense(ExpenseEditorViewModel expense, ExpenseItem snapshot)
    {
        expense.Id = snapshot.Id;
        expense.IsActive = snapshot.IsActive;
        expense.Title = snapshot.Title;
        expense.Type = snapshot.Type ?? "";
        expense.Company = snapshot.Company ?? "";
        expense.Link = snapshot.Link ?? "";
        expense.Notes = snapshot.Notes ?? "";
        expense.Price = snapshot.Price;
        expense.Taxes = snapshot.Taxes;
        expense.People = snapshot.People;
        expense.Quantity = snapshot.Quantity;
        expense.Currency = snapshot.Currency;
        expense.ExchangeRateToBase = snapshot.ExchangeRateToBase;
        expense.PaidAmount = snapshot.PaidAmount;
    }

    private async void UpdateExchangeRates_Click(object sender, RoutedEventArgs e)
    {
        await UpdateExchangeRatesAsync();
    }

    private async void UpdateSingleExchangeRate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CurrencyRateViewModel rate })
        {
            await UpdateExchangeRatesAsync([rate.Currency]);
        }
    }

    private void AddCurrencyRate_Click(object sender, RoutedEventArgs e)
    {
        var currency = NewCurrencyCodeBox.Text.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(currency))
        {
            ShowAddCurrencyError("Informe o código da moeda.");
            return;
        }

        if (currency.Length != 3)
        {
            ShowAddCurrencyError("Use o código ISO com 3 letras, como USD, CLP ou EUR.");
            return;
        }

        if (_viewModel.CurrencyRates.Any(rate => string.Equals(rate.Currency, currency, StringComparison.OrdinalIgnoreCase)))
        {
            ShowAddCurrencyError($"Moeda {currency} já cadastrada.");
            return;
        }

        AddCurrencyErrorText.Visibility = Visibility.Collapsed;
        var baseCurrency = _viewModel.BaseCurrencyCode;
        _viewModel.AddCurrencyRate(
            currency,
            string.Equals(currency, baseCurrency, StringComparison.OrdinalIgnoreCase) ? 1m : 1m,
            symbol: currency,
            name: currency);
        NewCurrencyCodeBox.Text = "";
        SaveExpensesInternal($"Moeda {currency} cadastrada.");
    }

    private void ShowAddCurrencyError(string message)
    {
        AddCurrencyErrorText.Text = message;
        AddCurrencyErrorText.Visibility = Visibility.Visible;
    }

    private void DeleteCurrencyRate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: CurrencyRateViewModel rate })
        {
            return;
        }

        if (_viewModel.RemoveCurrencyRate(rate, out var message))
        {
            SaveExpensesInternal(message);
        }
        else
        {
            _viewModel.StatusMessage = message;
            System.Windows.MessageBox.Show(this, message, "Moeda em uso", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private async Task UpdateExchangeRatesAsync(IReadOnlyList<string>? currenciesToUpdate = null)
    {
        if (_viewModel.CurrentTrip is null)
        {
            return;
        }

        var baseCurrency = string.IsNullOrWhiteSpace(_viewModel.CurrentTrip.BaseCurrency)
            ? "BRL"
            : _viewModel.CurrentTrip.BaseCurrency.Trim().ToUpperInvariant();
        if (!string.Equals(baseCurrency, "BRL", StringComparison.OrdinalIgnoreCase))
        {
            _viewModel.StatusMessage = "Atualização automática disponível por enquanto para base BRL.";
            return;
        }

        var currencies = currenciesToUpdate is not null
            ? currenciesToUpdate
                .Select(currency => currency.Trim().ToUpperInvariant())
                .Where(currency => !string.IsNullOrWhiteSpace(currency) && currency != baseCurrency)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
            : _viewModel.Expenses
                .Select(expense => expense.Currency.Trim().ToUpperInvariant())
                .Concat(_viewModel.CurrencyRates.Select(rate => rate.Currency.Trim().ToUpperInvariant()))
                .Where(currency => !string.IsNullOrWhiteSpace(currency) && currency != baseCurrency)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        if (currencies.Count == 0)
        {
            _viewModel.StatusMessage = "Nenhuma moeda estrangeira cadastrada para atualizar.";
            return;
        }

        try
        {
            var pairs = string.Join(",", currencies.Select(currency => $"{currency}-{baseCurrency}"));
            using var response = await _httpClient.GetAsync($"https://economia.awesomeapi.com.br/json/last/{pairs}");
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var updated = 0;
            foreach (var currency in currencies)
            {
                var key = $"{currency}{baseCurrency}";
                if (!json.RootElement.TryGetProperty(key, out var item) ||
                    !item.TryGetProperty("bid", out var bidProperty) ||
                    !decimal.TryParse(bidProperty.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var rate))
                {
                    continue;
                }

                _viewModel.AddCurrencyRate(currency, rate, DateTime.Now);
                updated++;
            }

            SaveExpensesInternal(updated == 0
                ? "Nenhuma cotação foi atualizada."
                : $"{updated} cotação(ões) atualizada(s). Itens com valor pago mantiveram a cotação do item.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            _viewModel.StatusMessage = $"Não foi possível atualizar cotações: {ex.Message}";
        }
    }

    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddTask();
        SaveTasksInternal("Nova tarefa salva automaticamente.");
        if (_viewModel.SelectedTask is not null)
        {
            _newTaskEdits.Add(_viewModel.SelectedTask);
        }
        BeginTaskEdit(_viewModel.SelectedTask);
    }

    private void DeleteTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskEditorViewModel task })
        {
            _viewModel.SelectedTask = task;
        }

        _viewModel.DeleteSelectedTask();
        SaveTasksInternal("Tarefa removida e salva.");
    }

    private void TasksList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _taskDragStartPoint = e.GetPosition(null);
        _taskDragSource = e.OriginalSource as DependencyObject;
        _pendingTaskDragIsGroup = FindAncestorWithTag(_taskDragSource, "GroupHeader") is not null;
    }

    private void TasksList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPosition = e.GetPosition(null);
        if (Math.Abs(currentPosition.X - _taskDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPosition.Y - _taskDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (_pendingTaskDragIsGroup)
        {
            if (FindTaskCategoryGroup(_taskDragSource) is { } group)
            {
                System.Windows.DragDrop.DoDragDrop(TasksList, group, System.Windows.DragDropEffects.Move);
            }
        }
        else if (_viewModel.SelectedTask is { IsEditing: false } task)
        {
            System.Windows.DragDrop.DoDragDrop(TasksList, task, System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Copy);
        }
    }

    // Como em Gastos: o cabeçalho arrasta a categoria inteira; um cartão se move dentro da categoria ou,
    // solto em outro grupo, passa para aquela categoria.
    private void TasksList_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(TaskCategoryGroupViewModel)))
        {
            e.Effects = System.Windows.DragDropEffects.Move;
        }
        else if (e.Data.GetData(typeof(TaskEditorViewModel)) is TaskEditorViewModel task)
        {
            e.Effects = FindTaskCategoryGroup(e.OriginalSource as DependencyObject) is not null
                ? MoveOrCopyEffect(e)
                : System.Windows.DragDropEffects.None;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void TasksList_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(typeof(TaskCategoryGroupViewModel)) is TaskCategoryGroupViewModel group)
        {
            if (FindTaskCategoryGroup(e.OriginalSource as DependencyObject) is { } targetGroup)
            {
                _viewModel.MoveTaskGroup(group, targetGroup);
            }

            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(TaskEditorViewModel)) is not TaskEditorViewModel task)
        {
            return;
        }

        var sourceGroup = _viewModel.TaskGroups.FirstOrDefault(g => g.Items.Contains(task));
        var targetTask = FindAncestor<ContentPresenter>(e.OriginalSource as DependencyObject)?.DataContext as TaskEditorViewModel;
        var dropGroup = FindTaskCategoryGroup(e.OriginalSource as DependencyObject);
        if (sourceGroup is not null && ReferenceEquals(sourceGroup, dropGroup))
        {
            // Solto no espaço do grupo, fora de um cartão: vai para o fim da categoria.
            targetTask ??= sourceGroup.Items[^1];
            if (IsCopyDrag(e)) _viewModel.CopyTask(task, targetTask);
            else               _viewModel.MoveTask(task, targetTask);
        }
        else if (dropGroup is not null)
        {
            var copy = IsCopyDrag(e);
            if (_viewModel.MoveTaskToGroup(task, dropGroup, targetTask, copy) is not null)
            {
                _viewModel.StatusMessage = copy
                    ? $"Tarefa copiada para \"{dropGroup.Name}\"."
                    : $"Tarefa movida para \"{dropGroup.Name}\".";
            }
        }

        e.Handled = true;
    }

    private static TaskCategoryGroupViewModel? FindTaskCategoryGroup(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is ContentPresenter { DataContext: TaskCategoryGroupViewModel group })
            {
                return group;
            }

            current = ParentOf(current);
        }

        return null;
    }

    private void SelectTaskCard_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskEditorViewModel task })
        {
            return;
        }

        _viewModel.SelectedTask = task;
        if (e.ClickCount == 2)
        {
            if (task.IsEditing)
            {
                RejectTaskEdit(task);
            }
            else
            {
                BeginTaskEdit(task);
            }

            e.Handled = true;
        }
    }

    private void EditTask_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskEditorViewModel task })
        {
            _viewModel.SelectedTask = task;
        }

        BeginTaskEdit(_viewModel.SelectedTask);
    }

    private void CompleteTaskEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskEditorViewModel task })
        {
            CompleteTaskEdit(task);
        }
    }

    private void RejectTaskEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskEditorViewModel task })
        {
            return;
        }

        RejectTaskEdit(task);
    }

    private void TaskEditView_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: TaskEditorViewModel task })
        {
            return;
        }

        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
        {
            CompleteTaskEdit(task);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            RejectTaskEdit(task);
            e.Handled = true;
        }
    }

    private void BeginTaskEdit(TaskEditorViewModel? task)
    {
        if (task is null)
        {
            _viewModel.StatusMessage = "Selecione uma tarefa para editar.";
            return;
        }

        foreach (var item in _viewModel.AllTasks)
        {
            item.IsEditing = ReferenceEquals(item, task);
        }

        if (!_taskEditSnapshots.ContainsKey(task))
        {
            _taskEditSnapshots[task] = task.ToTaskItem();
        }

        _viewModel.SelectedTask = task;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindTaskTitleEditor(task) is { } editor)
            {
                editor.Focus();
                editor.SelectAll();
            }
        });
    }

    private void CompleteTaskEdit(TaskEditorViewModel task)
    {
        task.IsEditing = false;
        _viewModel.RefreshTaskGroups();
        _viewModel.SelectedTask = task;
        _taskEditSnapshots.Remove(task);
        _newTaskEdits.Remove(task);
        SaveTasksInternal($"Tarefa salva em {DateTime.Now:HH:mm}.");
    }

    private void RejectTaskEdit(TaskEditorViewModel task)
    {
        if (_newTaskEdits.Remove(task))
        {
            _viewModel.SelectedTask = task;
            _taskEditSnapshots.Remove(task);
            _viewModel.DeleteSelectedTask();
            SaveTasksInternal("Nova tarefa descartada.");
            return;
        }

        if (_taskEditSnapshots.Remove(task, out var snapshot))
        {
            RestoreTask(task, snapshot);
        }

        task.IsEditing = false;
        _viewModel.RefreshTaskGroups();
        _viewModel.SelectedTask = task;
        SaveTasksInternal("Edição descartada.");
    }

    private static void RestoreTask(TaskEditorViewModel task, TaskItem snapshot)
    {
        task.Id = snapshot.Id;
        task.Title = snapshot.Title;
        task.Status = snapshot.Status == "done" ? "done" : "pending";
        task.Category = snapshot.Category ?? "";
        task.Notes = snapshot.Notes ?? "";
    }

    private System.Windows.Controls.TextBox? FindTaskTitleEditor(TaskEditorViewModel task)
    {
        // A lista é agrupada por categoria: procura o cartão da tarefa em qualquer grupo.
        return FindTaskCard(TasksList, task) is { } card
            ? FindVisualChildByName<System.Windows.Controls.TextBox>(card, "TaskTitleEditor")
            : null;
    }

    private static ContentPresenter? FindTaskCard(DependencyObject parent, TaskEditorViewModel task)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ContentPresenter { Content: TaskEditorViewModel vm } presenter && ReferenceEquals(vm, task))
            {
                return presenter;
            }

            if (FindTaskCard(child, task) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static T? FindVisualChildByName<T>(DependencyObject parent, string name) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typed && typed.Name == name)
            {
                return typed;
            }

            var nested = FindVisualChildByName<T>(child, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    // Formato do arrasto de um grupo de dicas (o grupo do ListBox é um CollectionViewGroup interno do WPF;
    // o arrasto leva só o nome da categoria).
    private const string TipGroupDragFormat = "UltraViagem.TipGroup";

    private void TipsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _tipDragStartPoint = e.GetPosition(null);
        _tipDragSource = e.OriginalSource as DependencyObject;
        _pendingTipDragIsGroup = FindAncestorWithTag(_tipDragSource, "GroupHeader") is not null;

        // Com Ctrl, o ListBox desmarcaria o item já selecionado (e o arrasto-cópia não começaria).
        // Seleciona o item clicado e impede o comportamento padrão.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)
            && FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is LinkEditorViewModel { IsEditing: false } tip)
        {
            _viewModel.SelectedTip = tip;
            TipsList.Focus();
            e.Handled = true;
        }
    }

    private void TipsList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPosition = e.GetPosition(null);
        if (Math.Abs(currentPosition.X - _tipDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPosition.Y - _tipDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (_pendingTipDragIsGroup)
        {
            if (FindGroupName(_tipDragSource) is { } groupName)
            {
                System.Windows.DragDrop.DoDragDrop(TipsList, new System.Windows.DataObject(TipGroupDragFormat, groupName), System.Windows.DragDropEffects.Move);
            }
        }
        else if (_viewModel.SelectedTip is { IsEditing: false } tip)
        {
            System.Windows.DragDrop.DoDragDrop(TipsList, tip, System.Windows.DragDropEffects.Move | System.Windows.DragDropEffects.Copy);
        }
    }

    // Como em tarefas e gastos: o cabeçalho arrasta a categoria inteira; um cartão se move dentro da categoria ou,
    // solto em outro grupo, passa para aquela categoria.
    private void TipsList_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        var overGroup = FindGroupName(e.OriginalSource as DependencyObject) is not null;
        if (e.Data.GetDataPresent(TipGroupDragFormat))
        {
            e.Effects = overGroup ? System.Windows.DragDropEffects.Move : System.Windows.DragDropEffects.None;
        }
        else if (e.Data.GetDataPresent(typeof(LinkEditorViewModel)))
        {
            e.Effects = overGroup ? MoveOrCopyEffect(e) : System.Windows.DragDropEffects.None;
        }
        else
        {
            e.Effects = System.Windows.DragDropEffects.None;
        }

        e.Handled = true;
    }

    private void TipsList_Drop(object sender, System.Windows.DragEventArgs e)
    {
        var dropGroup = FindGroupName(e.OriginalSource as DependencyObject);

        if (e.Data.GetData(TipGroupDragFormat) is string groupName)
        {
            if (dropGroup is not null)
            {
                _viewModel.MoveTipGroup(groupName, dropGroup);
            }

            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(LinkEditorViewModel)) is not LinkEditorViewModel tip || dropGroup is null)
        {
            return;
        }

        var targetTip = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as LinkEditorViewModel;
        var copy = IsCopyDrag(e);
        if (string.Equals(tip.CategoryName, dropGroup, StringComparison.OrdinalIgnoreCase))
        {
            // Solto no espaço do grupo, fora de um cartão: vai para o fim da categoria.
            targetTip ??= _viewModel.Tips.LastOrDefault(t => string.Equals(t.CategoryName, dropGroup, StringComparison.OrdinalIgnoreCase));
            if (targetTip is not null)
            {
                if (copy) _viewModel.CopyTip(tip, targetTip);
                else      _viewModel.MoveTip(tip, targetTip);
            }
        }
        else if (_viewModel.MoveTipToGroup(tip, dropGroup, targetTip, copy) is not null)
        {
            _viewModel.StatusMessage = copy
                ? $"Dica copiada para \"{dropGroup}\"."
                : $"Dica movida para \"{dropGroup}\".";
        }

        e.Handled = true;
    }


    /// <summary>ListBoxItem da dica (a lista é agrupada, então procura dentro dos grupos).</summary>
    private ListBoxItem? FindTipItem(LinkEditorViewModel tip) => FindTipItem(TipsList, tip);

    private static ListBoxItem? FindTipItem(DependencyObject parent, LinkEditorViewModel tip)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ListBoxItem { DataContext: LinkEditorViewModel vm } item && ReferenceEquals(vm, tip))
            {
                return item;
            }

            if (FindTipItem(child, tip) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private void ShowTips_Click(object sender, RoutedEventArgs e)       => ShowTips();
    private void ShowTips_Header_Click(object sender, MouseButtonEventArgs e) => ShowTips();

    private void AddTip_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddTip();
        SaveTipsInternal("Nova dica salva automaticamente.");
        if (_viewModel.SelectedTip is { } created) BeginTipEdit(created);
    }

    private void DeleteTip_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.DeleteSelectedTip();
        SaveTipsInternal("Dica removida e salva.");
    }

    private void SaveTasks_Click(object sender, RoutedEventArgs e)
    {
        SaveTasksInternal($"Tarefas salvas em {DateTime.Now:HH:mm}.");
    }

    private void SaveTips_Click(object sender, RoutedEventArgs e)
    {
        SaveTipsInternal($"Dicas salvas em {DateTime.Now:HH:mm}.");
    }

    private void ShowFiles_Click(object sender, RoutedEventArgs e)        => ShowFiles();
    private void ShowFiles_Header_Click(object sender, MouseButtonEventArgs e) => ShowFiles();

    private void ShowMap_Click(object sender, RoutedEventArgs e)          => ShowMap();
    private void ShowMap_Header_Click(object sender, MouseButtonEventArgs e)   => ShowMap();

    private void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        var trip = _viewModel.CurrentTrip;
        if (trip is null) return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Exportar PDF",
            Filter = "PDF|*.pdf",
            FileName = trip.SuggestedPdfFileName()
        };

        if (dialog.ShowDialog(this) != true) return;

        try
        {
            TripPdfExporter.Export(trip, dialog.FileName);
            _viewModel.StatusMessage = "PDF exportado com sucesso.";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dialog.FileName,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Erro ao exportar PDF:\n{ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenMyMaps_Click(object sender, RoutedEventArgs e)
    {
        OpenUrl(_viewModel.MyMapsUrl, "Nenhum link do Google My Maps cadastrado.");
    }

    private async void OverviewMapBrowser_NavigationCompleted(object sender,
        Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess || OverviewMapBrowser.CoreWebView2 is null) return;

        // Injeta CSS + MutationObserver para esconder o header do Google My Maps.
        // O MutationObserver é necessário porque o header carrega dinamicamente
        // após o NavigationCompleted e precisa ser ocultado quando aparecer.
        await OverviewMapBrowser.CoreWebView2.ExecuteScriptAsync(@"
            (function() {
                const SELECTORS = [
                    '.i4ewOd-pzNkMb-haAclf',
                    '.QUIbkc',
                    '.mapTitle',
                    'div[role=""banner""]',
                    '.widget-titlecard',
                    '.titlecard',
                    'div[jsaction*=""titlecard""]'
                ];
                function hideHeader() {
                    SELECTORS.forEach(sel => {
                        document.querySelectorAll(sel).forEach(el => {
                            el.style.setProperty('display', 'none', 'important');
                        });
                    });
                }
                hideHeader();
                new MutationObserver(hideHeader).observe(
                    document.documentElement, { childList: true, subtree: true }
                );
            })();
        ");
    }

    private void SaveMap_Click(object sender, RoutedEventArgs e)
    {
        SaveMapInternal($"Mapa salvo em {DateTime.Now:HH:mm}.", forceReload: true);
    }

    private void MapUrlBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        SaveMapInternal("Link do mapa salvo.");
    }

    private void MapUrlBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        SaveMapInternal("Link do mapa salvo.");
        Keyboard.ClearFocus();
        e.Handled = true;
    }

    private void AttachFiles_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.OpenFileDialog
        {
            Title = "Selecione arquivos para anexar",
            Multiselect = true,
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != Forms.DialogResult.OK)
        {
            return;
        }

        AddAttachmentFiles(dialog.FileNames);
    }

    private void DeleteAttachment_Click(object sender, RoutedEventArgs e)
    {
        SelectAttachmentFromSender(sender);
        DeleteSelectedAttachmentWithConfirmation();
    }

    private void RenameAttachment_Click(object sender, RoutedEventArgs e)
    {
        if (SelectAttachmentFromSender(sender) is { } attachment)
        {
            BeginAttachmentEdit(attachment);
        }
    }

    private void RenameSelectedAttachment()
    {
        if (_viewModel.SelectedAttachment is not { } attachment)
        {
            _viewModel.StatusMessage = "Selecione um arquivo para renomear.";
            return;
        }

        var newName = ShowRenameDialog(attachment.File);
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, attachment.File, StringComparison.Ordinal))
        {
            return;
        }

        attachment.File = newName.Trim();
        SaveAttachmentsInternal($"Arquivo renomeado para {attachment.File}.");
    }

    private void AttachmentEditView_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AttachmentEditorViewModel attachment } editView ||
            e.NewFocus is DependencyObject newFocus && IsDescendantOf(newFocus, editView))
        {
            return;
        }

        CompleteAttachmentEdit(attachment);
    }

    private void AttachmentEditView_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: AttachmentEditorViewModel attachment })
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            CompleteAttachmentEdit(attachment);
            AttachmentsList.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelAttachmentEdit(attachment);
            AttachmentsList.Focus();
            e.Handled = true;
        }
    }

    private void BeginAttachmentEdit(AttachmentEditorViewModel attachment)
    {
        _viewModel.SelectedAttachment = attachment;
        if (!attachment.IsEditing)
        {
            _attachmentEditSnapshots[attachment] = (attachment.File, attachment.Category);
        }

        attachment.IsEditing = true;

        Dispatcher.BeginInvoke(() =>
        {
            if (FindAttachmentItem(AttachmentsList, attachment) is { } item &&
                FindVisualChild<System.Windows.Controls.TextBox>(item) is { } input)
            {
                input.Focus();
                var nameOnly = Path.GetFileNameWithoutExtension(attachment.File);
                input.Select(0, nameOnly.Length);
            }
        });
    }

    private void CompleteAttachmentEdit(AttachmentEditorViewModel attachment)
    {
        if (!attachment.IsEditing)
        {
            return;
        }

        attachment.IsEditing = false;
        _attachmentEditSnapshots.Remove(attachment, out var snapshot);
        _viewModel.RefreshAttachmentGroups(); // a categoria pode ter mudado: o arquivo vai para o grupo dela

        var renamed = !string.Equals(snapshot.File, attachment.File, StringComparison.Ordinal);
        var recategorized = !string.Equals(snapshot.Category?.Trim(), attachment.Category.Trim(), StringComparison.Ordinal);
        SaveAttachmentsInternal(renamed
            ? $"Arquivo renomeado para {attachment.File}."
            : recategorized
                ? $"\"{attachment.File}\" agora em \"{attachment.CategoryName}\"."
                : "Arquivo salvo.");
    }

    private void CancelAttachmentEdit(AttachmentEditorViewModel attachment)
    {
        if (_attachmentEditSnapshots.Remove(attachment, out var snapshot))
        {
            attachment.File = snapshot.File;
            attachment.Category = snapshot.Category;
        }

        attachment.IsEditing = false;
        _viewModel.RefreshAttachmentGroups();
        _viewModel.StatusMessage = "Edição cancelada.";
    }

    private AttachmentEditorViewModel? SelectAttachmentFromSender(object sender)
    {
        if ((sender as FrameworkElement)?.DataContext is not AttachmentEditorViewModel attachment)
        {
            return null;
        }

        _viewModel.SelectedAttachment = attachment;
        return attachment;
    }

    private void DeleteSelectedAttachmentWithConfirmation()
    {
        if (_viewModel.SelectedAttachment is null)
        {
            _viewModel.StatusMessage = "Selecione um arquivo para excluir da lista.";
            return;
        }

        var fileName = _viewModel.SelectedAttachment.File;
        var result = System.Windows.MessageBox.Show(
            $"Excluir \"{fileName}\" desta viagem?\n\nO arquivo também será apagado da pasta da viagem.",
            "Confirmar exclusão",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        var path = Path.Combine(_viewModel.TripPath, fileName);
        if (File.Exists(path))
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException ex)
            {
                _viewModel.StatusMessage = $"Não foi possível apagar {fileName}: {ex.Message}";
                return;
            }
            catch (UnauthorizedAccessException ex)
            {
                _viewModel.StatusMessage = $"Sem permissão para apagar {fileName}: {ex.Message}";
                return;
            }
        }

        _viewModel.DeleteSelectedAttachment();
        SaveAttachmentsInternal("Arquivo excluído da pasta e salvo.");
    }

    private void AttachmentsGrid_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (IsEditingText(e.OriginalSource))
        {
            return;
        }

        if (e.Key == Key.Delete)
        {
            DeleteSelectedAttachmentWithConfirmation();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F2)
        {
            if (_viewModel.SelectedAttachment is { } attachment)
            {
                BeginAttachmentEdit(attachment);
            }
            e.Handled = true;
        }
    }

    private static bool IsEditingText(object originalSource)
    {
        var current = originalSource as DependencyObject;
        while (current is not null)
        {
            if (current is System.Windows.Controls.TextBox)
            {
                return true;
            }

            current = ParentOf(current);
        }

        return false;
    }

    // Formato do arrasto de um grupo de arquivos (leva só o nome da categoria).
    private const string AttachmentGroupDragFormat = "UltraViagem.AttachmentGroup";

    private void AttachmentsList_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        _attachmentDragStartPoint = e.GetPosition(null);
        _attachmentDragSource = e.OriginalSource as DependencyObject;
        _pendingAttachmentDragIsGroup = FindAncestorWithTag(_attachmentDragSource, "GroupHeader") is not null;
    }

    private void AttachmentsList_PreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var currentPosition = e.GetPosition(null);
        if (Math.Abs(currentPosition.X - _attachmentDragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPosition.Y - _attachmentDragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        if (_pendingAttachmentDragIsGroup)
        {
            if (FindGroupName(_attachmentDragSource) is { } groupName)
            {
                System.Windows.DragDrop.DoDragDrop(AttachmentsList, new System.Windows.DataObject(AttachmentGroupDragFormat, groupName), System.Windows.DragDropEffects.Move);
            }
        }
        else if (_viewModel.SelectedAttachment is { IsEditing: false } attachment)
        {
            System.Windows.DragDrop.DoDragDrop(AttachmentsList, attachment, System.Windows.DragDropEffects.Move);
        }
    }

    private void AttachmentsList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FindAncestor<System.Windows.Controls.Button>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (FindAncestor<System.Windows.Controls.TextBox>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is not { DataContext: AttachmentEditorViewModel attachment })
        {
            return;
        }

        _viewModel.SelectedAttachment = attachment;
        OpenSelectedAttachment();
        e.Handled = true;
    }

    // Como em dicas: o cabeçalho arrasta a categoria inteira; um cartão se move dentro da categoria ou, solto em
    // outro grupo, passa para aquela categoria. Arquivos do Explorer soltos num grupo já entram nessa categoria.
    private void AttachmentsList_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        var overGroup = FindGroupName(e.OriginalSource as DependencyObject) is not null;
        if (e.Data.GetDataPresent(AttachmentGroupDragFormat) || e.Data.GetDataPresent(typeof(AttachmentEditorViewModel)))
        {
            e.Effects = overGroup ? System.Windows.DragDropEffects.Move : System.Windows.DragDropEffects.None;
            e.Handled = true;
            return;
        }

        FilesPanel_DragOver(sender, e);
    }

    private void AttachmentsList_Drop(object sender, System.Windows.DragEventArgs e)
    {
        var dropGroup = FindGroupName(e.OriginalSource as DependencyObject);

        if (e.Data.GetData(AttachmentGroupDragFormat) is string groupName)
        {
            if (dropGroup is not null)
            {
                _viewModel.MoveAttachmentGroup(groupName, dropGroup);
                SaveAttachmentsInternal("Ordem dos arquivos salva.");
            }

            e.Handled = true;
            return;
        }

        if (e.Data.GetData(typeof(AttachmentEditorViewModel)) is AttachmentEditorViewModel attachment)
        {
            if (dropGroup is not null)
            {
                var target = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext as AttachmentEditorViewModel;
                if (string.Equals(attachment.CategoryName, dropGroup, StringComparison.OrdinalIgnoreCase))
                {
                    // Solto no espaço do grupo, fora de um cartão: vai para o fim da categoria.
                    target ??= _viewModel.Attachments.LastOrDefault(a => string.Equals(a.CategoryName, dropGroup, StringComparison.OrdinalIgnoreCase));
                    if (target is not null)
                    {
                        _viewModel.MoveAttachment(attachment, target);
                        SaveAttachmentsInternal("Ordem dos arquivos salva.");
                    }
                }
                else if (_viewModel.MoveAttachmentToGroup(attachment, dropGroup, target))
                {
                    SaveAttachmentsInternal($"\"{attachment.File}\" movido para \"{dropGroup}\" e salvo.");
                }
            }

            e.Handled = true;
            return;
        }

        // Arquivos do Explorer: soltos sobre um grupo, já entram na categoria dele.
        if (e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            var paths = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
            AddAttachmentFiles(paths ?? [], dropGroup is null ? null : AppViewModel.CategoryForGroup(dropGroup));
        }

        e.Handled = true;
    }

    /// <summary>Nome da categoria do grupo (ListBox agrupado) sob o elemento: cabeçalho, cartão ou espaço do grupo.</summary>
    private static string? FindGroupName(DependencyObject? current) =>
        (FindAncestor<GroupItem>(current)?.DataContext as System.Windows.Data.CollectionViewGroup)?.Name?.ToString();

    private static ListBoxItem? FindAttachmentItem(DependencyObject parent, AttachmentEditorViewModel attachment)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ListBoxItem { DataContext: AttachmentEditorViewModel vm } item && ReferenceEquals(vm, attachment))
            {
                return item;
            }

            if (FindAttachmentItem(child, attachment) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private void SaveAttachments_Click(object sender, RoutedEventArgs e)
    {
        SaveAttachmentsInternal($"Arquivos salvos em {DateTime.Now:HH:mm}.");
    }

    private void OpenSelectedFile_Click(object sender, RoutedEventArgs e)
    {
        OpenSelectedAttachment();
    }

    private void OpenSelectedAttachment()
    {
        if (_viewModel.SelectedAttachment is null)
        {
            _viewModel.StatusMessage = "Selecione um arquivo para abrir.";
            return;
        }

        var path = Path.Combine(_viewModel.TripPath, _viewModel.SelectedAttachment.File);
        if (!File.Exists(path))
        {
            _viewModel.StatusMessage = "Arquivo não encontrado na pasta da viagem.";
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true
        });
    }

    private void FilesPanel_DragOver(object sender, System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void FilesPanel_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            return;
        }

        var paths = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
        AddAttachmentFiles(paths ?? []);
        e.Handled = true;
    }

    private void OverviewCard_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        OverviewPanel.ScrollToVerticalOffset(OverviewPanel.VerticalOffset - e.Delta);
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T typed)
            {
                return typed;
            }

            current = ParentOf(current);
        }

        return null;
    }

    private string? ShowRenameDialog(string currentName, string title = "Renomear arquivo", string label = "Novo nome do arquivo")
    {
        var dialog = new Window
        {
            Title = title,
            Owner = this,
            Width = 460,
            Height = 190,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Background = (System.Windows.Media.Brush)FindResource("PanelBackground")
        };
        var input = new System.Windows.Controls.TextBox
        {
            Text = currentName,
            FontSize = 16,
            Margin = new Thickness(0, 6, 0, 16),
            Padding = new Thickness(8, 6, 8, 6)
        };
        var result = currentName;
        var saveButton = new System.Windows.Controls.Button
        {
            Content = "Renomear",
            Style = (Style)FindResource("PrimaryButton"),
            MinWidth = 96
        };
        var cancelButton = new System.Windows.Controls.Button
        {
            Content = "Cancelar",
            Style = (Style)FindResource("SecondaryButton"),
            MinWidth = 88,
            Margin = new Thickness(0, 0, 10, 0)
        };

        saveButton.Click += (_, _) =>
        {
            result = input.Text;
            dialog.DialogResult = true;
        };
        cancelButton.Click += (_, _) => dialog.DialogResult = false;

        var actions = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right
        };
        actions.Children.Add(cancelButton);
        actions.Children.Add(saveButton);

        var content = new StackPanel { Margin = new Thickness(18) };
        content.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = (System.Windows.Media.Brush)FindResource("MutedTextBrush")
        });
        content.Children.Add(input);
        content.Children.Add(actions);
        dialog.Content = content;
        dialog.Loaded += (_, _) =>
        {
            input.Focus();
            var nameOnly = Path.GetFileNameWithoutExtension(currentName);
            input.Select(0, nameOnly.Length);
        };

        return dialog.ShowDialog() == true ? result : null;
    }

    private void EditTipCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LinkEditorViewModel tip })
        {
            BeginTipEdit(tip);
        }
    }

    private void TipsList_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.F2 && _viewModel.SelectedTip is not null)
        {
            BeginTipEdit(_viewModel.SelectedTip);
            e.Handled = true;
        }
    }

    private void TipEditView_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LinkEditorViewModel tip } editView ||
            e.NewFocus is DependencyObject newFocus && IsDescendantOf(newFocus, editView))
        {
            return;
        }

        CompleteTipEdit(tip);
    }

    private void TipEditView_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LinkEditorViewModel tip })
        {
            return;
        }

        // Shift+Enter no texto da dica quebra a linha (o campo aceita várias linhas); Enter sozinho aceita a edição.
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) != 0
            && e.OriginalSource is System.Windows.Controls.TextBox { AcceptsReturn: true })
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            CompleteTipEdit(tip);
            TipsList.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelTipEdit(tip);
            TipsList.Focus();
            e.Handled = true;
        }
    }

    private void TipReadView_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2 ||
            sender is not FrameworkElement { DataContext: LinkEditorViewModel tip } ||
            e.OriginalSource is not DependencyObject source ||
            FindVisualAncestor<System.Windows.Controls.Button>(source) is not null ||
            FindVisualAncestor<System.Windows.Documents.Hyperlink>(source) is not null)
        {
            return;
        }

        BeginTipEdit(tip);
        e.Handled = true;
    }

    private void BeginTipEdit(LinkEditorViewModel tip)
    {
        _viewModel.SelectedTip = tip;
        if (!tip.IsEditing)
        {
            _tipEditSnapshots[tip] = (tip.Title, tip.Url, tip.Category);
        }

        tip.IsEditing = true;

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindTipItem(tip) is { } item &&
                FindVisualChild<System.Windows.Controls.TextBox>(item) is { } input)
            {
                input.Focus();
                input.SelectAll();
            }
        });
    }

    private void CompleteTipEdit(LinkEditorViewModel tip)
    {
        if (!tip.IsEditing)
        {
            return;
        }

        tip.IsEditing = false;
        _tipEditSnapshots.Remove(tip);
        _viewModel.RefreshTipGroups(); // a categoria pode ter mudado: a dica vai para o grupo dela
        SaveTipsInternal("Dica atualizada e salva.");
    }

    private void CancelTipEdit(LinkEditorViewModel tip)
    {
        if (_tipEditSnapshots.Remove(tip, out var snapshot))
        {
            tip.Title = snapshot.Title;
            tip.Url = snapshot.Url;
            tip.Category = snapshot.Category;
        }

        tip.IsEditing = false;
        _viewModel.RefreshTipGroups();
        _viewModel.StatusMessage = "Edição cancelada.";
    }

    private void DeleteTipCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LinkEditorViewModel tip })
        {
            _viewModel.SelectedTip = tip;
            _viewModel.DeleteSelectedTip();
            SaveTipsInternal("Dica removida e salva.");
        }
    }

    private void OpenUrl(string? url, string emptyMessage)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            _viewModel.StatusMessage = emptyMessage;
            return;
        }

        if (!LinkEditorViewModel.IsHttpUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            _viewModel.StatusMessage = "O link informado não parece ser uma URL válida.";
            return;
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = uri.ToString(),
            UseShellExecute = true
        });
    }

    private void RefreshMapBrowsers(bool forceReload = false)
    {
        var url = _viewModel.MyMapsUrl;
        var embedUrl = BuildMyMapsEmbedUrl(url);
        var hasMap = embedUrl is not null;
        OverviewMapPlaceholder.Visibility = hasMap ? Visibility.Collapsed : Visibility.Visible;
        MainMapPlaceholder.Visibility = hasMap ? Visibility.Collapsed : Visibility.Visible;

        if (embedUrl is null)
        {
            NavigateBrowserToBlank(OverviewMapBrowser);
            NavigateBrowserToBlank(MainMapBrowser);
            return;
        }

        if (forceReload)
        {
            ForceReloadMapBrowser(OverviewMapBrowser, embedUrl);
            ForceReloadMapBrowser(MainMapBrowser, embedUrl);
        }
        else
        {
            NavigateMapBrowser(OverviewMapBrowser, embedUrl);
            NavigateMapBrowser(MainMapBrowser, embedUrl);
        }
    }

    /// <summary>
    /// Garante que o mapa recarregue completamente, destruindo o contexto JavaScript anterior
    /// (incluindo zoom e estado do Google Maps SDK).
    /// Se o browser já está em blank, navega direto para a URL (estado JS já limpo).
    /// Se está num mapa, faz blank → URL via NavigationCompleted.
    /// Nota: não usa Source = blank quando já estamos em blank porque DependencyProperty
    /// ignora atribuições com o mesmo valor e NavigationCompleted nunca chegaria.
    /// </summary>
    private static void ForceReloadMapBrowser(Microsoft.Web.WebView2.Wpf.WebView2 browser, string embedUrl)
    {
        browser.Tag = embedUrl;

        var isAtBlank = browser.Source is null
            || browser.Source.ToString().StartsWith("about:", StringComparison.OrdinalIgnoreCase);

        if (isAtBlank)
        {
            // JS context já está limpo; navega direto para evitar o no-op da DependencyProperty
            browser.Source = new Uri(embedUrl);
            return;
        }

        void OnNavigationCompleted(object? sender, Microsoft.Web.WebView2.Core.CoreWebView2NavigationCompletedEventArgs e)
        {
            browser.NavigationCompleted -= OnNavigationCompleted;
            browser.Source = new Uri(embedUrl);
        }

        browser.NavigationCompleted += OnNavigationCompleted;
        browser.Source = new Uri("about:blank");
    }

    private static string? BuildMyMapsEmbedUrl(string url)
    {
        if (!LinkEditorViewModel.IsHttpUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return null;
        }

        var mid = GetQueryParameter(uri.Query, "mid");
        if (string.IsNullOrWhiteSpace(mid))
        {
            var match = Regex.Match(uri.AbsolutePath, @"/maps/d/(?:u/\d+/)?(?:viewer|edit|embed)/([^/?#]+)", RegexOptions.IgnoreCase);
            if (match.Success)
            {
                mid = Uri.UnescapeDataString(match.Groups[1].Value);
            }
        }

        if (string.IsNullOrWhiteSpace(mid))
        {
            return uri.ToString();
        }

        return $"https://www.google.com/maps/d/embed?mid={Uri.EscapeDataString(mid)}";
    }

    private static void NavigateMapBrowser(Microsoft.Web.WebView2.Wpf.WebView2 browser, string embedUrl)
    {
        if (string.Equals(browser.Tag as string, embedUrl, StringComparison.Ordinal))
        {
            return;
        }

        browser.Tag = embedUrl;
        browser.Source = new Uri(embedUrl);
    }

    private static string? GetQueryParameter(string query, string name)
    {
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            if (pieces.Length == 2 && string.Equals(Uri.UnescapeDataString(pieces[0]), name, StringComparison.OrdinalIgnoreCase))
            {
                return Uri.UnescapeDataString(pieces[1].Replace("+", " "));
            }
        }

        return null;
    }

    private static void NavigateBrowserToBlank(Microsoft.Web.WebView2.Wpf.WebView2 browser)
    {
        if (string.Equals(browser.Tag as string, "about:blank", StringComparison.Ordinal))
        {
            return;
        }

        browser.Tag = "about:blank";
        browser.Source = new Uri("about:blank");
    }

    private static bool IsDescendantOf(DependencyObject child, DependencyObject parent)
    {
        var current = child;
        while (current is not null)
        {
            if (ReferenceEquals(current, parent))
            {
                return true;
            }

            current = ParentOf(current);
        }

        return false;
    }

    private static T? FindVisualChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T typedChild)
            {
                return typedChild;
            }

            var descendant = FindVisualChild<T>(child);
            if (descendant is not null)
            {
                return descendant;
            }
        }

        return null;
    }

    private static T? FindVisualAncestor<T>(DependencyObject child)
        where T : DependencyObject
    {
        var current = child;
        while (current is not null)
        {
            if (current is T typedCurrent)
            {
                return typedCurrent;
            }

            current = ParentOf(current);
        }

        return null;
    }

    private void ShowAllTasks_Click(object sender, RoutedEventArgs e) => _viewModel.TaskFilter = "all";
    private void ShowPendingTasks_Click(object sender, RoutedEventArgs e) => _viewModel.TaskFilter = "pending";
    private void ShowDoneTasks_Click(object sender, RoutedEventArgs e) => _viewModel.TaskFilter = "done";

    private void ViewModel_TasksChanged(object? sender, EventArgs e)
    {
        if (_isLoadingTrip || _isSavingTasks)
        {
            return;
        }

        SaveTasksInternal($"Salvo automaticamente às {DateTime.Now:HH:mm}.");
    }

    private void ViewModel_TipsChanged(object? sender, EventArgs e)
    {
        if (_isLoadingTrip || _isSavingTips)
        {
            return;
        }

        SaveTipsInternal($"Salvo automaticamente às {DateTime.Now:HH:mm}.");
    }

    private void ViewModel_AttachmentsChanged(object? sender, EventArgs e)
    {
        if (_isLoadingTrip || _isSavingAttachments)
        {
            return;
        }

        SaveAttachmentsInternal($"Salvo automaticamente às {DateTime.Now:HH:mm}.");
    }

    private void ViewModel_ExpensesChanged(object? sender, EventArgs e)
    {
        if (_isLoadingTrip || _isSavingExpenses)
        {
            return;
        }

        _expensesSaveTimer.Stop();
        _expensesSaveTimer.Start();
    }

    private void ExpensesSaveTimer_Tick(object? sender, EventArgs e)
    {
        _expensesSaveTimer.Stop();
        SaveExpensesInternal($"Salvo automaticamente às {DateTime.Now:HH:mm}.");
    }

    private void LoadRepository(string rootPath)
    {
        _repository = new TripRepository(rootPath);
        var config = _repository.LoadOrCreateConfig();
        var configLoaded = _repository.IsConfigAvailable;
        var tripIds = _repository.GetTripIds();
        var selectedTripId = config.RecentTrips.FirstOrDefault(tripIds.Contains) ?? tripIds.FirstOrDefault();
        var selectionItems = BuildTripSelectionItems(tripIds, config);


        _isLoadingTrip = true;
        _viewModel.SetTripsRoot(rootPath, tripIds, selectionItems, selectedTripId);
        _isLoadingTrip = false;

        // Sem a lista de recentes, a viagem aberta é só a primeira da pasta: não a registra como a última usada
        LoadTrip(selectedTripId, updateRecents: configLoaded);
        if (tripIds.Count == 0)
        {
            _viewModel.StatusMessage = "Repositório selecionado. Nenhuma viagem encontrada ainda.";
        }
        else if (_viewModel.CurrentTrip is not null) // senão, mantém o aviso de que a viagem não abriu
        {
            _viewModel.StatusMessage = $"Repositório selecionado com {tripIds.Count} viagem(ns).";
        }
        if (!configLoaded)
        {
            _viewModel.StatusMessage = "O config.json está ocupado ou ilegível: favoritos e última viagem não foram carregados. Reabra o app para tentar de novo.";
        }
    }

    private void LoadTrip(string? tripId, bool updateRecents = true)
    {
        if (_repository is null || string.IsNullOrWhiteSpace(tripId))
        {
            _isLoadingTrip = true;
            _viewModel.LoadTrip(null, null);
            _isLoadingTrip = false;
            return;
        }

        var folderPath = Path.Combine(_repository.RootPath, tripId);
        // Com gravação pendente, a versão da memória é mais nova que a do arquivo
        var trip = _unsavedTrips.GetValueOrDefault(folderPath) ?? _repository.LoadTrip(tripId);
        _isLoadingTrip = true;
        _viewModel.LoadTrip(trip, folderPath);
        _isLoadingTrip = false;

        // Se o config.json estiver ocupado, a viagem abre do mesmo jeito; só a lista de recentes não é atualizada
        if (updateRecents) AddRecentTrip(tripId);
        var config = _repository.LoadOrCreateConfig();
        RefreshTripSelectionItems(config);
        _viewModel.IsCurrentTripFavorite = trip is not null && config.FavoriteTrips.Contains(tripId);

        _viewModel.StatusMessage = trip is null
            ? $"Não foi possível abrir {tripId}: o trip.json está ocupado ou ilegível. Selecione a viagem de novo para tentar."
            : $"Viagem {trip.Title} carregada.";
        RefreshMapBrowsers();

        if (TripDetailsPanel.Visibility == Visibility.Visible)
        {
            PopulateTripDetailsPanel();
        }

        if (trip is not null)
        {
            Dispatcher.BeginInvoke(CheckTripFolderConsistency, System.Windows.Threading.DispatcherPriority.Loaded);
        }
    }

    private void CheckTripFolderConsistency()
    {
        CheckUnattachedFiles();
        CheckMissingAttachments();
    }

    private void CheckUnattachedFiles()
    {
        var tripPath = _viewModel.TripPath;
        if (!Directory.Exists(tripPath)) return;

        var attached = _viewModel.Attachments
            .Select(a => a.File)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var unattached = Directory
            .GetFiles(tripPath)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(f => !string.Equals(f, "trip.json", StringComparison.OrdinalIgnoreCase))
            .Where(f => !attached.Contains(f))
            .OrderBy(f => f)
            .ToList();

        if (unattached.Count == 0) return;

        var dialog = new UnattachedFilesDialog(unattached) { Owner = this };
        dialog.ShowDialog();

        switch (dialog.Result)
        {
            case UnattachedFilesAction.Incorporate:
                _isSavingAttachments = true;
                try
                {
                    foreach (var fileName in unattached)
                        _viewModel.AddAttachment(fileName);
                }
                finally
                {
                    _isSavingAttachments = false;
                }
                SaveAttachmentsInternal(unattached.Count == 1
                    ? "1 arquivo incorporado aos anexos."
                    : $"{unattached.Count} arquivos incorporados aos anexos.");
                break;

            case UnattachedFilesAction.Delete:
                foreach (var fileName in unattached)
                {
                    try { File.Delete(Path.Combine(tripPath, fileName)); }
                    catch { }
                }
                _viewModel.StatusMessage = unattached.Count == 1
                    ? "1 arquivo excluído da pasta."
                    : $"{unattached.Count} arquivos excluídos da pasta.";
                break;
        }
    }

    private void CheckMissingAttachments()
    {
        var tripPath = _viewModel.TripPath;
        var missing = _viewModel.Attachments
            .Where(a => !File.Exists(Path.Combine(tripPath, a.File)))
            .ToList();

        if (missing.Count == 0) return;

        var dialog = new MissingAttachmentsDialog(missing.Select(a => a.File).ToList()) { Owner = this };
        dialog.ShowDialog();

        if (dialog.Result == MissingAttachmentsAction.Remove)
        {
            _isSavingAttachments = true;
            try { _viewModel.RemoveAttachmentsSilent(missing); }
            finally { _isSavingAttachments = false; }
            SaveAttachmentsInternal(missing.Count == 1
                ? "1 anexo removido da lista."
                : $"{missing.Count} anexos removidos da lista.");
        }
    }

    private void ShowOverview()
    {
        OverviewPanel.Visibility = Visibility.Visible;
        TripDetailsPanel.Visibility = Visibility.Collapsed;
        ItineraryPanel.Visibility = Visibility.Collapsed;
        BudgetPanel.Visibility = Visibility.Collapsed;
        TasksPanel.Visibility = Visibility.Collapsed;
        TipsPanel.Visibility = Visibility.Collapsed;
        MapPanel.Visibility = Visibility.Collapsed;
        FilesPanel.Visibility = Visibility.Collapsed;
        SetActiveNav(OverviewNavButton);
        RefreshMapBrowsers();
    }

    private void ShowItinerary()
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        TripDetailsPanel.Visibility = Visibility.Collapsed;
        ItineraryPanel.Visibility = Visibility.Visible;
        ItineraryPanel.Focus();
        BudgetPanel.Visibility = Visibility.Collapsed;
        TasksPanel.Visibility = Visibility.Collapsed;
        TipsPanel.Visibility = Visibility.Collapsed;
        MapPanel.Visibility = Visibility.Collapsed;
        FilesPanel.Visibility = Visibility.Collapsed;
        SetActiveNav(ItineraryNavButton);
        // Aguarda o layout do pai ser concluído antes de recalcular os slots
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,
            new Action(() => RecalcItinerarySlotWidth(ItineraryPanel.ActualWidth)));
    }

    private void ShowTasks()
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        TripDetailsPanel.Visibility = Visibility.Collapsed;
        ItineraryPanel.Visibility = Visibility.Collapsed;
        BudgetPanel.Visibility = Visibility.Collapsed;
        TasksPanel.Visibility = Visibility.Visible;
        TipsPanel.Visibility = Visibility.Collapsed;
        MapPanel.Visibility = Visibility.Collapsed;
        FilesPanel.Visibility = Visibility.Collapsed;
        SetActiveNav(TasksNavButton);
    }

    private void ShowBudget()
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        TripDetailsPanel.Visibility = Visibility.Collapsed;
        ItineraryPanel.Visibility = Visibility.Collapsed;
        BudgetPanel.Visibility = Visibility.Visible;
        TasksPanel.Visibility = Visibility.Collapsed;
        TipsPanel.Visibility = Visibility.Collapsed;
        MapPanel.Visibility = Visibility.Collapsed;
        FilesPanel.Visibility = Visibility.Collapsed;
        SetActiveNav(BudgetNavButton);
    }

    private void ShowTips()
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        TripDetailsPanel.Visibility = Visibility.Collapsed;
        ItineraryPanel.Visibility = Visibility.Collapsed;
        BudgetPanel.Visibility = Visibility.Collapsed;
        TasksPanel.Visibility = Visibility.Collapsed;
        TipsPanel.Visibility = Visibility.Visible;
        MapPanel.Visibility = Visibility.Collapsed;
        FilesPanel.Visibility = Visibility.Collapsed;
        SetActiveNav(TipsNavButton);
    }

    private void ShowMap()
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        TripDetailsPanel.Visibility = Visibility.Collapsed;
        ItineraryPanel.Visibility = Visibility.Collapsed;
        BudgetPanel.Visibility = Visibility.Collapsed;
        TasksPanel.Visibility = Visibility.Collapsed;
        TipsPanel.Visibility = Visibility.Collapsed;
        MapPanel.Visibility = Visibility.Visible;
        FilesPanel.Visibility = Visibility.Collapsed;
        SetActiveNav(MapNavButton);
        RefreshMapBrowsers();
    }

    private void ShowFiles()
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        TripDetailsPanel.Visibility = Visibility.Collapsed;
        ItineraryPanel.Visibility = Visibility.Collapsed;
        BudgetPanel.Visibility = Visibility.Collapsed;
        TasksPanel.Visibility = Visibility.Collapsed;
        TipsPanel.Visibility = Visibility.Collapsed;
        MapPanel.Visibility = Visibility.Collapsed;
        FilesPanel.Visibility = Visibility.Visible;
        SetActiveNav(FilesNavButton);
    }

    private void ShowTripDetails()
    {
        OverviewPanel.Visibility = Visibility.Collapsed;
        TripDetailsPanel.Visibility = Visibility.Visible;
        ItineraryPanel.Visibility = Visibility.Collapsed;
        BudgetPanel.Visibility = Visibility.Collapsed;
        TasksPanel.Visibility = Visibility.Collapsed;
        TipsPanel.Visibility = Visibility.Collapsed;
        MapPanel.Visibility = Visibility.Collapsed;
        FilesPanel.Visibility = Visibility.Collapsed;
        SetActiveNav(TripDetailsNavButton);
    }

    private void SetActiveNav(System.Windows.Controls.Button activeButton)
    {
        foreach (var button in new[] { OverviewNavButton, TripDetailsNavButton, ItineraryNavButton, BudgetNavButton, TasksNavButton, TipsNavButton, MapNavButton, FilesNavButton })
        {
            button.Tag = null;
        }
        activeButton.Tag = "Active";
    }

    private void SaveTasksInternal(string message)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            _viewModel.StatusMessage = "Nenhuma viagem carregada para salvar.";
            return;
        }

        _isSavingTasks = true;
        _viewModel.ApplyTasksToTrip();
        SaveCurrentTrip(message);
        _isSavingTasks = false;
    }

    private void SaveItineraryInternal(string message)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            _viewModel.StatusMessage = "Nenhuma viagem carregada para salvar.";
            return;
        }

        _viewModel.ApplyItineraryToTrip();
        SaveCurrentTrip(message);
    }

    private void ViewModel_ItineraryChanged(object? sender, EventArgs e)
    {
        // Auto-save is handled explicitly by user actions; no auto-save here.
        _viewModel.RefreshPendingSummary();
    }

    private void AddItineraryDay_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddItineraryDay();
        SaveItineraryInternal($"Dia adicionado ao roteiro.");
    }

    private void RemoveItineraryDay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ItineraryDayViewModel day })
            return;

        var result = System.Windows.MessageBox.Show(
            $"Remover \"{day.Title}\" e todas as suas atividades?",
            "Remover Dia",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes)
            return;

        _viewModel.ClearAllActivityDims();
        _viewModel.ClearAllDayDims();
        _viewModel.RemoveItineraryDay(day);
        SaveItineraryInternal("Dia removido do roteiro.");
    }

    // Marca/desmarca a pendência de todas as atividades dos dias da versão ativa (o banco fica de fora).
    // Se houver alguma marcada, desmarca todas; se não houver nenhuma, marca todas. Pede confirmação.
    private void TogglePendingAll_Click(object sender, RoutedEventArgs e)
    {
        var total = _viewModel.ItineraryActivityCount;
        if (total == 0)
        {
            _viewModel.StatusMessage = "Nenhuma atividade no roteiro.";
            return;
        }

        var marked = _viewModel.PendingActivityCount;
        var clear  = marked > 0;
        var question = clear
            ? $"Desmarcar a pendência de {(marked == 1 ? "1 atividade" : $"{marked} atividades")}?"
            : $"Marcar {(total == 1 ? "a atividade" : $"todas as {total} atividades")} com pendência?";

        var confirm = System.Windows.MessageBox.Show(question, "Pendências",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;

        _viewModel.SetAllActivitiesPending(!clear);
        SaveItineraryInternal(clear ? "Pendências desmarcadas." : "Atividades marcadas com pendência.");
    }

    /// <summary>
    /// Abre o editor inline da atividade (dia ou banco), fechando qualquer outra edição, e foca o campo Título.
    /// Usado no duplo clique e ao criar uma atividade nova.
    /// </summary>
    private void BeginActivityEdit(ItineraryActivityViewModel activity)
    {
        var day = _viewModel.FindDayForActivity(activity);
        var bankRow = day is null ? _viewModel.FindBankRowForActivity(activity) : null;
        if (day is null && bankRow is null) return;

        foreach (var d in _viewModel.Itinerary) d.RejectEdit();
        foreach (var r in _viewModel.BankRows) r.RejectEdit();
        _viewModel.ClearAllActivityDims();
        _viewModel.ClearAllDayDims();

        if (day is not null)
        {
            day.BeginEdit(activity);
            _viewModel.SetDayFocus(day);
            foreach (var d in _viewModel.Itinerary)
                if (d != day)
                    foreach (var a in d.Activities)
                        a.IsDimmed = true;
        }
        else
        {
            bankRow!.BeginEdit(activity);
        }

        FocusEditTitle();
    }

    /// <summary>
    /// Foca (e seleciona) o campo de nome do editor aberto: o TextBox visível marcado com Tag="EditTitle"
    /// (título da atividade, no dia ou no banco, e descrição do gasto). Roda depois do layout, quando o editor já existe.
    /// </summary>
    private void FocusEditTitle()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FindVisibleTaggedTextBox(this, "EditTitle") is { } box)
            {
                box.Focus();
                box.SelectAll();
            }
        });
    }

    private static System.Windows.Controls.TextBox? FindVisibleTaggedTextBox(DependencyObject parent, string tag)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false }) continue;
            if (child is System.Windows.Controls.TextBox tb && Equals(tb.Tag, tag)) return tb;
            if (FindVisibleTaggedTextBox(child, tag) is { } found) return found;
        }
        return null;
    }

    private void AddItineraryActivity_Click(object sender, RoutedEventArgs e)
    {
        var targetDay = _viewModel.SelectedActivity is not null
            ? _viewModel.FindDayForActivity(_viewModel.SelectedActivity)
            : _viewModel.Itinerary.FirstOrDefault();

        if (targetDay is null)
        {
            _viewModel.StatusMessage = "Adicione um dia antes de criar atividades.";
            return;
        }

        _viewModel.AddActivity(targetDay);
        SaveItineraryInternal("Nova atividade adicionada.");
        if (_viewModel.SelectedActivity is { } created) BeginActivityEdit(created);
    }

    private void DeleteSelectedActivity_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.RemoveSelectedActivity();
        SaveItineraryInternal("Atividade removida.");
    }

    private void ToggleBank_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.IsBankExpanded = !_viewModel.IsBankExpanded;
    }

    private void AddBankRow_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddBankRow();
        SaveItineraryInternal($"Linha adicionada ao banco.");
    }

    private void RemoveBankRow_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.RemoveBankRow();
        SaveItineraryInternal($"Linha removida do banco.");
    }

    private void AddBankActivity_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddBankActivity();
        SaveItineraryInternal("Nova atividade adicionada ao banco.");
        if (_viewModel.SelectedActivity is { } created) BeginActivityEdit(created);
    }

    // ── Inline edit handlers ────────────────────────────────────────────────

    private void EditTypeCombo_DropDownOpened(object sender, EventArgs e) => _typeComboOpen = true;
    private void EditTypeCombo_DropDownClosed(object sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => _typeComboOpen = false, System.Windows.Threading.DispatcherPriority.Input);

    private ItineraryDayViewModel? _dragDay;

    private void DayHandle_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not ItineraryDayViewModel day) return;
        _dragDay = day;
        day.IsDragging = true;
        Mouse.OverrideCursor = System.Windows.Input.Cursors.SizeNS;
        fe.CaptureMouse();
        e.Handled = true;
    }

    private void DayHandle_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_dragDay is null || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(ItineraryDaysList);
        _viewModel.MoveDay(_dragDay, GetDayIndexAtPosition(pos));
    }

    private void DayHandle_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragDay is null) return;
        if (sender is FrameworkElement fe) fe.ReleaseMouseCapture();
        _dragDay.IsDragging = false;
        _dragDay = null;
        Mouse.OverrideCursor = null;
        SaveItineraryInternal("Dias reordenados.");
        e.Handled = true;
    }

    private int GetDayIndexAtPosition(System.Windows.Point posInList)
    {
        for (int i = 0; i < ItineraryDaysList.Items.Count; i++)
        {
            if (ItineraryDaysList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) continue;
            var top = c.TranslatePoint(new System.Windows.Point(0, 0), ItineraryDaysList).Y;
            if (posInList.Y < top + c.ActualHeight / 2) return i;
        }
        return ItineraryDaysList.Items.Count - 1;
    }

    private void DayLabel_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        if (sender is FrameworkElement fe && fe.DataContext is ItineraryDayViewModel day)
        {
            var wasEditing = day.IsEditingDay;
            foreach (var d in _viewModel.Itinerary) { d.RejectEdit(); d.RejectDayEdit(); }
            foreach (var r in _viewModel.BankRows) r.RejectEdit();
            _viewModel.ClearAllActivityDims();
            _viewModel.ClearAllDayDims();
            if (!wasEditing)
            {
                day.BeginDayEdit();
                _viewModel.SetDayFocus(day);
            }
            e.Handled = true;
        }
    }

    private void AcceptDayEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ItineraryDayViewModel day)
        {
            day.AcceptDayEdit();
            _viewModel.ClearAllDayDims();
            SaveItineraryInternal("Dia atualizado.");
        }
    }

    private void RejectDayEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is ItineraryDayViewModel day)
        {
            day.RejectDayEdit();
            _viewModel.ClearAllDayDims();
        }
    }

    private void AcceptEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        if (fe.DataContext is ItineraryDayViewModel day)
            day.AcceptEdit();
        else if (fe.DataContext is BankRowViewModel bankRow)
            bankRow.AcceptEdit();
        else return;
        _viewModel.ClearAllActivityDims();
        _viewModel.ClearAllDayDims();
        SaveItineraryInternal("Atividade atualizada.");
    }

    private void RejectEdit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        if (fe.DataContext is ItineraryDayViewModel day)
            day.RejectEdit();
        else if (fe.DataContext is BankRowViewModel bankRow)
            bankRow.RejectEdit();
        else return;
        _viewModel.ClearAllActivityDims();
        _viewModel.ClearAllDayDims();
    }

    private void CopyEditActivity_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        ItineraryActivityViewModel? target = null;
        if (fe.DataContext is ItineraryDayViewModel day && day.EditingActivity is not null)
        {
            target = day.EditingActivity;
            day.AcceptEdit();
        }
        else if (fe.DataContext is BankRowViewModel bankRow && bankRow.EditingActivity is not null)
        {
            target = bankRow.EditingActivity;
            bankRow.AcceptEdit();
        }
        if (target is null) return;
        _viewModel.ClearAllActivityDims();
        _viewModel.ClearAllDayDims();
        _viewModel.SelectedActivity = target;
        _viewModel.CopySelectedActivity();
        SaveItineraryInternal("Atividade duplicada.");
    }

    private void CopyStyleActivity_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        ItineraryActivityViewModel? target = null;
        if (fe.DataContext is ItineraryDayViewModel day && day.EditingActivity is not null)
            target = day.EditingActivity;
        else if (fe.DataContext is BankRowViewModel bankRow && bankRow.EditingActivity is not null)
            target = bankRow.EditingActivity;
        if (target is null) return;
        _viewModel.CopyStyle(target);
    }

    private void PasteStyleActivity_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        ItineraryActivityViewModel? target = null;
        if (fe.DataContext is ItineraryDayViewModel day && day.EditingActivity is not null)
            target = day.EditingActivity;
        else if (fe.DataContext is BankRowViewModel bankRow && bankRow.EditingActivity is not null)
            target = bankRow.EditingActivity;
        if (target is null) return;
        _viewModel.PasteStyle(target);
    }

    private void DeleteEditActivity_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        ItineraryActivityViewModel? target = null;
        if (fe.DataContext is ItineraryDayViewModel day && day.EditingActivity is not null)
        {
            target = day.EditingActivity;
            day.RejectEdit();
        }
        else if (fe.DataContext is BankRowViewModel bankRow && bankRow.EditingActivity is not null)
        {
            target = bankRow.EditingActivity;
            bankRow.RejectEdit();
        }
        if (target is null) return;
        _viewModel.ClearAllActivityDims();
        _viewModel.ClearAllDayDims();
        _viewModel.SelectedActivity = target;
        _viewModel.RemoveSelectedActivity();
        SaveItineraryInternal("Atividade removida.");
    }

    private void EditActivityIcon_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button btn || btn.Tag is not string icon) return;
        if (btn.DataContext is ItineraryDayViewModel day && day.EditingActivity is not null)
            day.EditingActivity.EditIcon = icon;
        else if (btn.DataContext is BankRowViewModel bankRow && bankRow.EditingActivity is not null)
            bankRow.EditingActivity.EditIcon = icon;
    }

    private static readonly int[] _activityPaletteOle =
    [
        HexToOle("#DBEAFE"), HexToOle("#E0F2FE"), HexToOle("#DCFCE7"), HexToOle("#FEF3C7"),
        HexToOle("#FCE7F3"), HexToOle("#FEE2E2"), HexToOle("#EDE9FE"), HexToOle("#CFFAFE"),
        HexToOle("#D1FAE5"), HexToOle("#FEF9C3"), HexToOle("#E2E8F0"), HexToOle("#FFE4E6"),
    ];

    private static int HexToOle(string hex)
    {
        var h = hex.TrimStart('#');
        int r = Convert.ToInt32(h[0..2], 16);
        int g = Convert.ToInt32(h[2..4], 16);
        int b = Convert.ToInt32(h[4..6], 16);
        return System.Drawing.ColorTranslator.ToOle(System.Drawing.Color.FromArgb(r, g, b));
    }

    private void EditActivityColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;
        ItineraryActivityViewModel? editingActivity = null;
        if (fe.DataContext is ItineraryDayViewModel day) editingActivity = day.EditingActivity;
        else if (fe.DataContext is BankRowViewModel bankRow) editingActivity = bankRow.EditingActivity;
        if (editingActivity is null) return;

        var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, CustomColors = _activityPaletteOle };
        var hex = (editingActivity.EditColor ?? "#DBEAFE").TrimStart('#');
        if (hex.Length == 6
            && int.TryParse(hex[0..2], System.Globalization.NumberStyles.HexNumber, null, out int r)
            && int.TryParse(hex[2..4], System.Globalization.NumberStyles.HexNumber, null, out int g)
            && int.TryParse(hex[4..6], System.Globalization.NumberStyles.HexNumber, null, out int b))
            dlg.Color = System.Drawing.Color.FromArgb(r, g, b);
        if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            editingActivity.EditColor = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
    }

    private void ItineraryPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var mods = System.Windows.Input.Keyboard.Modifiers;
        var ctrl  = (mods & System.Windows.Input.ModifierKeys.Control) != 0;
        var shift = (mods & System.Windows.Input.ModifierKeys.Shift)   != 0;
        var step  = e.Delta > 0 ? 1 : -1;

        if (ctrl && !shift)
        {
            _viewModel.ItineraryBlockHeight += step * 4;
            SaveItineraryInternal($"Altura dos blocos: {_viewModel.ItineraryBlockHeight}px");
            e.Handled = true;
        }
        else if (shift && !ctrl)
        {
            _viewModel.ItineraryFontSize += step;
            SaveItineraryInternal($"Tamanho da fonte: {_viewModel.ItineraryFontSize}px");
            e.Handled = true;
        }
        else
        {
            // Os ScrollViewers internos dos canvases consomem o evento antes de chegar ao externo;
            // intercepta aqui no tunnel (PreviewMouseWheel) e rola diretamente o ScrollViewer externo.
            ItineraryScrollViewer.ScrollToVerticalOffset(
                ItineraryScrollViewer.VerticalOffset - e.Delta * 0.4);
            e.Handled = true;
        }
    }

    private void MultilineEditField_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter
            && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0)
        {
            if (sender is System.Windows.Controls.TextBox tb)
            {
                int caret = tb.CaretIndex;
                tb.Text = tb.Text.Insert(caret, "\n");
                tb.CaretIndex = caret + 1;
            }
            e.Handled = true; // não borbulha para o painel
        }
        // Enter simples: o ItineraryPanel_PreviewKeyDown (que roda antes, no túnel) aceita a edição.
        // Os campos têm AcceptsReturn="True" só para colar texto com várias linhas: sem isso, o TextBox
        // descarta tudo depois da primeira quebra de linha ao colar.
    }

    private void ItineraryPanel_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_typeComboOpen) return;

        // Ctrl pressionado no meio do arrasto de um bloco: passa a copiar (sem precisar mover o mouse)
        if (e.Key is Key.LeftCtrl or Key.RightCtrl && _draggingActivity is not null && _activityDragStarted)
        {
            UpdateActivityCopyMode(true);
            return;
        }

        // Atalhos de teclado do roteiro (apenas fora de campos de texto)
        bool focusedOnText = System.Windows.Input.Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase;
        if (!focusedOnText)
        {
            var mods  = System.Windows.Input.Keyboard.Modifiers;
            bool ctrl  = (mods & System.Windows.Input.ModifierKeys.Control) != 0;
            bool shift = (mods & System.Windows.Input.ModifierKeys.Shift)   != 0;

            // Ctrl+C — copia o bloco inteiro (também atualiza o clipboard de estilo)
            if (ctrl && !shift && e.Key == System.Windows.Input.Key.C)
            {
                _viewModel.CopyActivityToClipboard();
                if (_viewModel.HasActivityClipboard)
                    _viewModel.StatusMessage = "Bloco copiado.";
                e.Handled = true;
                return;
            }

            // Ctrl+Shift+V — cola apenas o estilo do bloco copiado no bloco selecionado
            if (ctrl && shift && e.Key == System.Windows.Input.Key.V && _viewModel.HasStyleClipboard)
            {
                var editingAct = _viewModel.Itinerary.Select(d => d.EditingActivity).FirstOrDefault(a => a is not null)
                              ?? _viewModel.BankRows.Select(r => r.EditingActivity).FirstOrDefault(a => a is not null);
                if (editingAct is not null)
                    _viewModel.PasteStyle(editingAct);
                else if (_viewModel.SelectedActivity is not null)
                {
                    _viewModel.PasteStyleToSelected();
                    SaveItineraryInternal("Estilo colado.");
                }
                e.Handled = true;
                return;
            }

            // Ctrl+V — cola o bloco copiado no dia/linha do bloco selecionado
            if (ctrl && !shift && e.Key == System.Windows.Input.Key.V && _viewModel.HasActivityClipboard)
            {
                if (_viewModel.PasteActivityFromClipboard())
                    SaveItineraryInternal("Bloco colado.");
                e.Handled = true;
                return;
            }

            // Ctrl+D — duplica o bloco selecionado ao lado
            if (ctrl && !shift && e.Key == System.Windows.Input.Key.D && _viewModel.SelectedActivity is not null)
            {
                _viewModel.CopySelectedActivity();
                SaveItineraryInternal("Atividade duplicada.");
                e.Handled = true;
                return;
            }
        }

        foreach (var day in _viewModel.Itinerary)
        {
            if (day.IsEditingDay)
            {
                if (e.Key == System.Windows.Input.Key.Enter
                    && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0)
                {
                    day.AcceptDayEdit();
                    _viewModel.ClearAllDayDims();
                    SaveItineraryInternal("Dia atualizado.");
                    e.Handled = true;
                }
                else if (e.Key == System.Windows.Input.Key.Escape)
                {
                    day.RejectDayEdit();
                    _viewModel.ClearAllDayDims();
                    e.Handled = true;
                }
                return;
            }

            if (!day.HasEditingBlock) continue;
            if (e.Key == System.Windows.Input.Key.Enter
                && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0)
            {
                day.AcceptEdit();
                _viewModel.ClearAllActivityDims();
                _viewModel.ClearAllDayDims();
                SaveItineraryInternal("Atividade atualizada.");
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                day.RejectEdit();
                _viewModel.ClearAllActivityDims();
                _viewModel.ClearAllDayDims();
                e.Handled = true;
            }
            return;
        }

        // Check bank rows for editing state
        foreach (var row in _viewModel.BankRows)
        {
            if (!row.HasEditingBlock) continue;
            if (e.Key == System.Windows.Input.Key.Enter
                && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0)
            {
                row.AcceptEdit();
                _viewModel.ClearAllActivityDims();
                SaveItineraryInternal("Atividade atualizada.");
                e.Handled = true;
            }
            else if (e.Key == System.Windows.Input.Key.Escape)
            {
                row.RejectEdit();
                _viewModel.ClearAllActivityDims();
                e.Handled = true;
            }
            return;
        }

        // P: marca/desmarca a atividade selecionada como "com pendência" (nenhuma edição ativa)
        if (e.Key == System.Windows.Input.Key.P
            && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None
            && System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase
            && _viewModel.SelectedActivity is not null)
        {
            var pending = _viewModel.ToggleSelectedActivityPending();
            SaveItineraryInternal(pending ? "Atividade marcada com pendência." : "Pendência removida.");
            e.Handled = true;
            return;
        }

        // DEL: exclui atividade selecionada (nenhuma edição ativa)
        if (e.Key == System.Windows.Input.Key.Delete && _viewModel.SelectedActivity is not null)
        {
            var title = _viewModel.SelectedActivity.Title;
            var confirm = System.Windows.MessageBox.Show(
                $"Excluir a atividade \"{title}\"?",
                "Excluir atividade",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.Yes);
            if (confirm == MessageBoxResult.Yes)
            {
                _viewModel.RemoveSelectedActivity();
                SaveItineraryInternal("Atividade excluída.");
            }
            e.Handled = true;
        }
    }

    private void SaveItinerary_Click(object sender, RoutedEventArgs e)
    {
        SaveItineraryInternal($"Roteiro salvo às {DateTime.Now:HH:mm}.");
    }

    // ── Version tab handlers ─────────────────────────────────────────────────

    private void AddVersion_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddVersion(duplicateCurrent: false);
        SaveItineraryInternal($"Nova versão adicionada.");
    }

    private void DuplicateVersion_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.AddVersion(duplicateCurrent: true);
        SaveItineraryInternal($"Versão duplicada.");
    }

    private void ShiftDate_Click(object sender, RoutedEventArgs e)
    {
        var startDate = _viewModel.CurrentTrip?.StartDate;
        var dt = startDate.HasValue
            ? new DateTime(startDate.Value.Year, startDate.Value.Month, startDate.Value.Day)
            : DateTime.Today;

        ShiftDateCalendar.SelectedDate = dt;
        ShiftDateCalendar.DisplayDate  = dt;

        ShiftDatePopup.IsOpen = !ShiftDatePopup.IsOpen;
    }

    private void ShiftDateCalendar_SelectedDatesChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ShiftDateCalendar.SelectedDate is not { } dt) return;
        ShiftDatePopup.IsOpen = false;
        _viewModel.ShiftItineraryStartDate(DateOnly.FromDateTime(dt));
        SaveItineraryInternal("Data do roteiro alterada.");
    }

    private void VersionTab_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ItineraryVersionTabViewModel tab }) return;
        e.Handled = true;

        if (e.ClickCount >= 2)
        {
            // Start inline rename
            tab.EditName = tab.Name;
            tab.IsRenaming = true;
            return;
        }

        // Single click: switch version (no-op if already active)
        if (!tab.IsActive && !tab.IsRenaming)
        {
            _viewModel.SwitchToVersion(tab.Id);
            SaveItineraryInternal($"Versão '{tab.Name}' ativada.");
        }
    }

    private void VersionTabRenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue && sender is System.Windows.Controls.TextBox tb)
        {
            tb.Focus();
            tb.SelectAll();
        }
    }

    private void VersionTabRename_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (sender is not System.Windows.Controls.TextBox { DataContext: ItineraryVersionTabViewModel tab }) return;
        if (e.Key == Key.Enter)
        {
            CommitVersionRename(tab);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            tab.IsRenaming = false;
            e.Handled = true;
        }
    }

    private void VersionTabRename_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox { DataContext: ItineraryVersionTabViewModel tab } && tab.IsRenaming)
            CommitVersionRename(tab);
    }

    private void CommitVersionRename(ItineraryVersionTabViewModel tab)
    {
        var name = tab.EditName?.Trim() ?? "";
        tab.IsRenaming = false;
        if (string.IsNullOrEmpty(name)) return;
        if (_viewModel.RenameVersion(tab.Id, name))
            SaveItineraryInternal($"Versão renomeada para '{name}'.");
    }

    private void DeleteVersion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ItineraryVersionTabViewModel tab }) return;

        if (_viewModel.VersionTabs.Count <= 1)
        {
            System.Windows.MessageBox.Show("Não é possível excluir a única versão do roteiro.",
                "Excluir versão", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var result = System.Windows.MessageBox.Show(
            $"Excluir a versão \"{tab.Name}\" e todas as suas atividades?",
            "Excluir versão", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (result != MessageBoxResult.Yes) return;

        if (_viewModel.DeleteVersion(tab.Id, out _))
            SaveItineraryInternal($"Versão excluída.");
    }

    private void ItineraryTimeline_SizeChanged(object sender, SizeChangedEventArgs e)
        => RecalcItinerarySlotWidth(e.NewSize.Width);

    private void RecalcItinerarySlotWidth(double panelWidth)
    {
        var availableWidth = panelWidth - 126; // 112 label column + ~2px border + 6px padding each side
        if (availableWidth > 0 && _viewModel.ItinerarySlotsPerDay > 0)
            _viewModel.ItinerarySlotWidth = availableWidth / _viewModel.ItinerarySlotsPerDay;
    }

    private void CopySelectedActivity_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.CopySelectedActivity();
        SaveItineraryInternal("Atividade copiada.");
    }

    private void ItineraryPanel_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_typeComboOpen) return;

        // Deselecionar apenas se não clicou em um bloco (o handler do bloco reseleciona)
        if (e.OriginalSource is not FrameworkElement src || src.DataContext is not ItineraryActivityViewModel)
            _viewModel.SelectedActivity = null;
    }

    private void DayCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Só dispara para cliques no fundo do Canvas (não em blocos de atividade)
        if (e.OriginalSource is not System.Windows.Controls.Canvas) return;
        if (sender is not System.Windows.Controls.Canvas canvas) return;

        ItineraryPanel.Focus();

        var pos = e.GetPosition(canvas);

        if (canvas.DataContext is ItineraryDayViewModel day)
        {
            int slot = Math.Clamp((int)(pos.X / day.SlotWidth), 0, _viewModel.ItinerarySlotsPerDay - 1);
            if (day.SelectedSlot == slot) _viewModel.ClearSlotSelection();
            else                          _viewModel.SelectEmptySlot(day, slot);
        }
        else if (canvas.DataContext is BankRowViewModel bankRow)
        {
            int slot = Math.Clamp((int)(pos.X / bankRow.SlotWidth), 0, _viewModel.ItinerarySlotsPerDay - 1);
            if (bankRow.SelectedSlot == slot) _viewModel.ClearSlotSelection();
            else                              _viewModel.SelectEmptySlot(bankRow, slot);
        }
        else return;

        e.Handled = true;
    }

    private void ActivityBlock_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement grid || grid.DataContext is not ItineraryActivityViewModel activity)
            return;

        ItineraryPanel.Focus(); // garante foco para atalhos de teclado (Ctrl+C etc.)

        // Double-click: toggle inline editor
        if (e.ClickCount == 2)
        {
            var day = _viewModel.FindDayForActivity(activity);
            var bankRow = day is null ? _viewModel.FindBankRowForActivity(activity) : null;
            if (day is not null || bankRow is not null)
            {
                var wasEditing = activity.IsEditing;
                foreach (var d in _viewModel.Itinerary) d.RejectEdit();
                foreach (var r in _viewModel.BankRows) r.RejectEdit();
                _viewModel.ClearAllActivityDims();
                _viewModel.ClearAllDayDims();
                if (!wasEditing) BeginActivityEdit(activity);
                e.Handled = true;
                return;
            }
        }

        _viewModel.SelectedActivity = activity;

        var pos = e.GetPosition(grid);
        var isResizeRight = pos.X >= grid.ActualWidth - 10;
        var isResizeLeft  = pos.X <= 10;
        var isResize = isResizeRight || isResizeLeft;

        _draggingActivity = isResize ? null : activity;
        _resizingActivity = isResize ? activity : null;
        _resizingLeft = isResizeLeft;
        _activitySourceDay = _viewModel.FindDayForActivity(activity);
        _activitySourceBankRow = _activitySourceDay is null ? _viewModel.FindBankRowForActivity(activity) : null;
        _activityDragTargetDay = null;
        _activityDragTargetBankRow = null;
        _activityDragOriginPoint = e.GetPosition(null);
        _activityDragGrabOffset = pos.X; // onde dentro do bloco o usuário segurou
        _activityOriginSlot = activity.StartSlot;
        _activityOriginDuration = activity.DurationSlots;
        _activityDragMoved = false;
        _activityDragStarted = false;
        _activityCopyLeftBehind = null;
        _activityDownSlot = activity.StartSlot;
        _activityCurrentDay = _activitySourceDay;
        _activityCurrentBankRow = _activitySourceBankRow;

        grid.CaptureMouse();
        e.Handled = true;
    }

    private void ActivityBlock_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_draggingActivity is null && _resizingActivity is null)
        {
            // Update cursor hint near edges
            if (sender is FrameworkElement grid)
            {
                var pos = e.GetPosition(grid);
                grid.Cursor = (pos.X >= grid.ActualWidth - 10 || pos.X <= 10)
                    ? System.Windows.Input.Cursors.SizeWE
                    : System.Windows.Input.Cursors.Arrow;
            }
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
            return;

        var currentPos = e.GetPosition(null);

        // Início do arrasto: passou do limiar em qualquer direção.
        if (!_activityDragStarted
            && (Math.Abs(currentPos.X - _activityDragOriginPoint.X) > 3 || Math.Abs(currentPos.Y - _activityDragOriginPoint.Y) > 3))
        {
            _activityDragStarted = true;
            _activityDragMoved = true;
            if (_draggingActivity is not null) _draggingActivity.IsDragging = true; // desenhado por cima durante o arraste
        }

        // Mover ou copiar conforme o Ctrl (pode ser pressionado/solto a qualquer momento, como nas outras telas)
        if (_draggingActivity is not null && _activityDragStarted)
            UpdateActivityCopyMode(Keyboard.Modifiers.HasFlag(ModifierKeys.Control));

        var delta = currentPos.X - _activityDragOriginPoint.X;
        if (Math.Abs(delta) > 3) _activityDragMoved = true;

        var slotWidth = _viewModel.ItinerarySlotWidth;
        var slotDelta = (int)Math.Round(delta / slotWidth);
        var slotsPerDay = _viewModel.ItinerarySlotsPerDay;

        if (_draggingActivity is not null)
        {
            var posInList = e.GetPosition(ItineraryDaysList);
            var targetDay = FindDayAtY(posInList.Y);
            var posInBank = e.GetPosition(BankRowsList);
            var targetBankRow = FindBankRowAtY(posInBank.Y);

            // Atualiza destaques de drop
            if (targetDay != _activityDragTargetDay)
            {
                if (_activityDragTargetDay != null) _activityDragTargetDay.IsDragTarget = false;
                _activityDragTargetDay = targetDay;
                if (_activityDragTargetDay != null && _activityDragTargetDay != _activitySourceDay)
                    _activityDragTargetDay.IsDragTarget = true;
            }
            if (targetBankRow != _activityDragTargetBankRow)
            {
                if (_activityDragTargetBankRow != null) _activityDragTargetBankRow.IsDragTarget = false;
                _activityDragTargetBankRow = targetBankRow;
                if (_activityDragTargetBankRow != null && _activityDragTargetBankRow != _activitySourceBankRow)
                    _activityDragTargetBankRow.IsDragTarget = true;
            }

            // Preview em tempo real: entra em novo dia ou nova linha de banco?
            var enteringDay = targetDay is not null && targetDay != _activityCurrentDay ? targetDay : null;
            var enteringBank = enteringDay is null && targetBankRow is not null && targetBankRow != _activityCurrentBankRow ? targetBankRow : null;

            if (enteringDay is not null)
            {
                // Move activity para o novo dia imediatamente
                _activityCurrentDay?.Activities.Remove(_draggingActivity);
                _activityCurrentBankRow?.Activities.Remove(_draggingActivity);

                var newSlot = Math.Clamp(
                    (int)Math.Round((posInList.X - 112 - _activityDragGrabOffset) / slotWidth),
                    0, slotsPerDay - _draggingActivity.DurationSlots);
                _draggingActivity.StartSlot = newSlot;
                enteringDay.Activities.Add(_draggingActivity);

                // Reinicia referência relativa para drags dentro do novo dia
                _activityOriginSlot = newSlot;
                _activityDragOriginPoint = currentPos;

                _activityCurrentDay = enteringDay;
                _activityCurrentBankRow = null;
            }
            else if (enteringBank is not null)
            {
                // Move activity para a nova linha de banco imediatamente
                _activityCurrentDay?.Activities.Remove(_draggingActivity);
                _activityCurrentBankRow?.Activities.Remove(_draggingActivity);

                var newSlot = Math.Clamp(
                    (int)Math.Round((posInBank.X - _activityDragGrabOffset) / slotWidth),
                    0, slotsPerDay - _draggingActivity.DurationSlots);
                _draggingActivity.StartSlot = newSlot;
                enteringBank.Activities.Add(_draggingActivity);

                // Reinicia referência relativa
                _activityOriginSlot = newSlot;
                _activityDragOriginPoint = currentPos;

                _activityCurrentDay = null;
                _activityCurrentBankRow = enteringBank;
            }
            else
            {
                // Mesmo container: atualiza slot por delta relativo (comportamento original)
                var newSlot = Math.Clamp(_activityOriginSlot + slotDelta, 0, slotsPerDay - _draggingActivity.DurationSlots);
                _draggingActivity.StartSlot = newSlot;
            }
        }
        else if (_resizingActivity is not null)
        {
            if (_resizingLeft)
            {
                // Borda esquerda: a borda direita fica fixa, StartSlot e DurationSlots mudam juntos
                var rightEdge = _activityOriginSlot + _activityOriginDuration;
                var newStart = Math.Clamp(_activityOriginSlot + slotDelta, 0, rightEdge - 1);
                _resizingActivity.StartSlot = newStart;
                _resizingActivity.DurationSlots = rightEdge - newStart;
            }
            else
            {
                // Borda direita: StartSlot fixo, apenas DurationSlots muda
                var newDuration = Math.Clamp(_activityOriginDuration + slotDelta, 1, slotsPerDay - _resizingActivity.StartSlot);
                _resizingActivity.DurationSlots = newDuration;
            }
        }

        e.Handled = true;
    }

    // Arrasto de bloco com Ctrl = copiar. Em modo cópia, uma cópia fica na posição de origem (dia/banco e slot do início
    // do arrasto) enquanto o bloco segue o mouse; soltar o Ctrl no meio do arrasto remove a cópia e volta a ser mover.
    // O cursor acompanha: mover ou copiar ("+"), os mesmos do drag-and-drop das outras telas.
    private void UpdateActivityCopyMode(bool copy)
    {
        if (_draggingActivity is null || !_activityDragStarted) return;

        var origin = _activitySourceDay?.Activities ?? _activitySourceBankRow?.Activities;
        if (copy && _activityCopyLeftBehind is null && origin is not null)
        {
            var leftBehind = _viewModel.CreateActivityCopy(_draggingActivity);
            leftBehind.StartSlot = _activityDownSlot;
            leftBehind.DurationSlots = _activityOriginDuration;
            origin.Insert(0, leftBehind); // índice 0: desenhado por baixo do bloco arrastado
            _activityCopyLeftBehind = leftBehind;
        }
        else if (!copy && _activityCopyLeftBehind is not null)
        {
            origin?.Remove(_activityCopyLeftBehind);
            _activityCopyLeftBehind = null;
        }

        Mouse.OverrideCursor = _activityCopyLeftBehind is not null ? OleDragCursors.Copy : OleDragCursors.Move;
    }

    // Garantia: o cursor de arrasto nunca fica preso se o botão for solto fora de um bloco.
    private void ItineraryPanel_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(Mouse.OverrideCursor, OleDragCursors.Move) || ReferenceEquals(Mouse.OverrideCursor, OleDragCursors.Copy))
            Mouse.OverrideCursor = null;
    }

    private void ItineraryPanel_PreviewKeyUp(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key is Key.LeftCtrl or Key.RightCtrl && _draggingActivity is not null && _activityDragStarted)
            UpdateActivityCopyMode(false);
    }

    private void ActivityBlock_MouseUp(object sender, MouseButtonEventArgs e)
    {
        Mouse.OverrideCursor = null;
        var moved = _activityDragMoved;
        var copied = _activityCopyLeftBehind is not null;

        // Arrasto-cópia que terminou no mesmo lugar de origem: descarta a cópia (nada muda).
        if (_activityCopyLeftBehind is not null && _draggingActivity is not null
            && _activityCurrentDay == _activitySourceDay && _activityCurrentBankRow == _activitySourceBankRow
            && _draggingActivity.StartSlot == _activityDownSlot)
        {
            _activitySourceDay?.Activities.Remove(_activityCopyLeftBehind);
            _activitySourceBankRow?.Activities.Remove(_activityCopyLeftBehind);
            moved = false;
            copied = false;
        }
        _activityCopyLeftBehind = null;
        _activityDragStarted = false;

        // O bloco solto fica por cima de qualquer bloco que já ocupe o lugar: vai para o fim da coleção
        // do dia/banco (a ordem define o empilhamento no Canvas e é a mesma gravada no trip.json).
        var dropped = _draggingActivity;
        var droppedContainer = _activityCurrentDay?.Activities ?? _activityCurrentBankRow?.Activities;
        if (dropped is not null) dropped.IsDragging = false;

        if (_activityDragTargetDay != null) _activityDragTargetDay.IsDragTarget = false;
        if (_activityDragTargetBankRow != null) _activityDragTargetBankRow.IsDragTarget = false;
        _draggingActivity = null;
        _resizingActivity = null;
        _activityDragTargetDay = null;
        _activitySourceDay = null;
        _activityDragTargetBankRow = null;
        _activitySourceBankRow = null;
        _activityCurrentDay = null;
        _activityCurrentBankRow = null;
        _activityDragMoved = false;

        ((FrameworkElement)sender).ReleaseMouseCapture();

        if (moved && dropped is not null && droppedContainer is not null)
        {
            var index = droppedContainer.IndexOf(dropped);
            if (index >= 0 && index < droppedContainer.Count - 1)
                droppedContainer.Move(index, droppedContainer.Count - 1);
        }

        // A movimentação cross-container já ocorreu em tempo real no MouseMove;
        // basta salvar se houve drag ou resize.
        if (moved)
            SaveItineraryInternal(copied
                ? $"Atividade copiada às {DateTime.Now:HH:mm}."
                : $"Roteiro atualizado às {DateTime.Now:HH:mm}.");

        e.Handled = true;
    }

    private ItineraryDayViewModel? FindDayAtY(double y)
    {
        for (int i = 0; i < ItineraryDaysList.Items.Count; i++)
        {
            if (ItineraryDaysList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container) continue;
            var topLeft = container.TranslatePoint(new System.Windows.Point(0, 0), ItineraryDaysList);
            if (y >= topLeft.Y && y < topLeft.Y + container.ActualHeight)
                return ItineraryDaysList.Items[i] as ItineraryDayViewModel;
        }
        return null;
    }

    private BankRowViewModel? FindBankRowAtY(double y)
    {
        for (int i = 0; i < BankRowsList.Items.Count; i++)
        {
            if (BankRowsList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container) continue;
            var topLeft = container.TranslatePoint(new System.Windows.Point(0, 0), BankRowsList);
            if (y >= topLeft.Y && y < topLeft.Y + container.ActualHeight)
                return BankRowsList.Items[i] as BankRowViewModel;
        }
        return null;
    }

    private void SaveExpensesInternal(string message)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            _viewModel.StatusMessage = "Nenhuma viagem carregada para salvar.";
            return;
        }

        _expensesSaveTimer.Stop();
        _isSavingExpenses = true;
        _viewModel.ApplyExpensesToTrip();
        SaveCurrentTrip(message);
        _isSavingExpenses = false;
    }

    private void SaveTipsInternal(string message)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            _viewModel.StatusMessage = "Nenhuma viagem carregada para salvar.";
            return;
        }

        _isSavingTips = true;
        _viewModel.ApplyTipsToTrip();
        SaveCurrentTrip(message);
        _isSavingTips = false;
    }

    private void SaveMapInternal(string message, bool forceReload = false)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            _viewModel.StatusMessage = "Nenhuma viagem carregada para salvar.";
            return;
        }

        var url = (_viewModel.MyMapsUrl ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(url))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                MapUrlError.Text = "URL inválida. Use um link que comece com http:// ou https://.";
                MapUrlError.Visibility = Visibility.Visible;
                return;
            }

            if (!uri.Host.Contains("google.com", StringComparison.OrdinalIgnoreCase) ||
                !uri.AbsolutePath.Contains("/maps", StringComparison.OrdinalIgnoreCase))
            {
                MapUrlError.Text = "O link não parece ser do Google My Maps (google.com/maps/d/…).";
                MapUrlError.Visibility = Visibility.Visible;
                return;
            }
        }

        MapUrlError.Visibility = Visibility.Collapsed;
        SaveCurrentTrip(message);
        RefreshMapBrowsers(forceReload);
    }

    private void SaveAttachmentsInternal(string message)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            _viewModel.StatusMessage = "Nenhuma viagem carregada para salvar.";
            return;
        }

        Directory.CreateDirectory(_viewModel.TripPath);
        _isSavingAttachments = true;
        if (!ApplyAttachmentRenames())
        {
            _isSavingAttachments = false;
            return;
        }

        _viewModel.ApplyAttachmentsToTrip();
        SaveCurrentTrip(message);
        _isSavingAttachments = false;
    }

    private bool ApplyAttachmentRenames()
    {
        foreach (var attachment in _viewModel.Attachments)
        {
            var rawName = attachment.File.Trim();
            var fileName = Path.GetFileName(rawName);
            if (string.IsNullOrWhiteSpace(fileName))
            {
                _viewModel.StatusMessage = "Nome de arquivo inválido.";
                return false;
            }
            if (fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                _viewModel.StatusMessage = $"O nome \"{fileName}\" contém caracteres inválidos.";
                return false;
            }

            if (rawName.EndsWith('.') || rawName.EndsWith(' '))
            {
                _viewModel.StatusMessage = $"O nome \"{rawName}\" não pode terminar com ponto ou espaço.";
                return false;
            }

            if (_windowsReservedNames.Contains(Path.GetFileNameWithoutExtension(fileName)))
            {
                _viewModel.StatusMessage = $"\"{fileName}\" é um nome reservado pelo Windows e não pode ser usado.";
                return false;
            }

            if (fileName != attachment.File)
            {
                attachment.File = fileName;
            }

            if (string.IsNullOrWhiteSpace(attachment.OriginalFile) ||
                string.Equals(attachment.OriginalFile, fileName, StringComparison.OrdinalIgnoreCase))
            {
                attachment.OriginalFile = fileName;
                continue;
            }

            var newExt = Path.GetExtension(fileName);
            var origExt = Path.GetExtension(attachment.OriginalFile);
            if (!string.IsNullOrEmpty(origExt) && !string.Equals(newExt, origExt, StringComparison.OrdinalIgnoreCase))
            {
                var extMsg = string.IsNullOrEmpty(newExt)
                    ? $"O arquivo será renomeado para \"{fileName}\" sem extensão.\n\nDeseja continuar?"
                    : $"A extensão será alterada de \"{origExt}\" para \"{newExt}\".\n\nDeseja continuar?";
                var extTitle = string.IsNullOrEmpty(newExt) ? "Remover extensão" : "Alterar extensão";
                var confirm = System.Windows.MessageBox.Show(extMsg, extTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes)
                {
                    attachment.File = attachment.OriginalFile;
                    return false;
                }
            }

            var oldPath = Path.Combine(_viewModel.TripPath, attachment.OriginalFile);
            var newPath = Path.Combine(_viewModel.TripPath, fileName);
            if (!File.Exists(oldPath))
            {
                attachment.OriginalFile = fileName;
                continue;
            }

            if (File.Exists(newPath))
            {
                _viewModel.StatusMessage = $"Já existe um arquivo chamado {fileName}.";
                return false;
            }

            try
            {
                File.Move(oldPath, newPath);
            }
            catch (IOException ex)
            {
                _viewModel.StatusMessage = $"Não foi possível renomear {attachment.OriginalFile}: {ex.Message}";
                return false;
            }
            attachment.OriginalFile = fileName;
        }

        return true;
    }

    private void AddAttachmentFiles(IEnumerable<string> paths, string? category = null)
    {
        if (_repository is null || _viewModel.CurrentTrip is null)
        {
            _viewModel.StatusMessage = "Nenhuma viagem carregada para anexar arquivos.";
            return;
        }

        Directory.CreateDirectory(_viewModel.TripPath);
        var added = 0;
        _isSavingAttachments = true;
        try
        {
            foreach (var sourcePath in paths.Where(File.Exists))
            {
                var fileName = Path.GetFileName(sourcePath);
                var destinationName = CreateUniqueAttachmentFileName(fileName);
                var destinationPath = Path.Combine(_viewModel.TripPath, destinationName);

                if (!string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destinationPath), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(sourcePath, destinationPath);
                }

                _viewModel.AddAttachment(destinationName, category);
                added++;
            }
        }
        finally
        {
            _isSavingAttachments = false;
        }

        if (added == 0)
        {
            _viewModel.StatusMessage = "Nenhum arquivo válido para anexar.";
            return;
        }

        var where = string.IsNullOrWhiteSpace(category) ? "" : $" em \"{category}\"";
        SaveAttachmentsInternal(added == 1 ? $"Arquivo anexado{where} e salvo." : $"{added} arquivos anexados{where} e salvos.");
    }

    private string CreateUniqueAttachmentFileName(string fileName)
    {
        var safeName = Path.GetFileName(fileName);
        var baseName = Path.GetFileNameWithoutExtension(safeName);
        var extension = Path.GetExtension(safeName);
        var candidate = safeName;
        var suffix = 2;

        while (File.Exists(Path.Combine(_viewModel.TripPath, candidate)) ||
               _viewModel.Attachments.Any(attachment => string.Equals(attachment.File, candidate, StringComparison.OrdinalIgnoreCase)))
        {
            candidate = $"{baseName}-{suffix}{extension}";
            suffix++;
        }

        return candidate;
    }

    private void RefreshTrips(string selectedTripId)
    {
        if (_repository is null)
        {
            return;
        }

        var tripIds = _repository.GetTripIds();
        var config = _repository.LoadOrCreateConfig();
        var selectionItems = BuildTripSelectionItems(tripIds, config);
        _isLoadingTrip = true;
        _viewModel.SetTripsRoot(_repository.RootPath, tripIds, selectionItems, selectedTripId);
        _isLoadingTrip = false;
        LoadTrip(selectedTripId);
    }

    private void AddRecentTrip(string tripId)
    {
        if (_repository is null)
        {
            return;
        }

        _repository.TryUpdateConfig(config =>
        {
            config.RecentTrips.Remove(tripId);
            config.RecentTrips.Insert(0, tripId);
        });
    }

    /// <summary>Grava o favorito. Devolve false (e avisa) se o config.json não puder ser gravado.</summary>
    private bool SetFavorite(string tripId, bool isFavorite)
    {
        if (_repository is null)
        {
            return false;
        }

        var saved = _repository.TryUpdateConfig(config =>
        {
            config.FavoriteTrips.Remove(tripId);
            if (isFavorite) config.FavoriteTrips.Add(tripId);
        });
        if (!saved)
        {
            _viewModel.StatusMessage = "Favorito não salvo: o config.json está ocupado ou ilegível. Tente de novo.";
            return false;
        }

        RefreshTripSelectionItems(_repository.LoadOrCreateConfig());
        if (string.Equals(_viewModel.SelectedTripId, tripId, StringComparison.OrdinalIgnoreCase))
        {
            _viewModel.IsCurrentTripFavorite = isFavorite;
        }
        return true;
    }

    private void RefreshTripSelectionItems(AppConfig config)
    {
        if (_repository is null)
        {
            return;
        }

        _viewModel.TripSelectionItems.ReplaceWith(BuildTripSelectionItems(_repository.GetTripIds(), config));
    }

    private IReadOnlyList<TripSelectionItem> BuildTripSelectionItems(IReadOnlyList<string> tripIds, AppConfig config)
    {
        if (_repository is null)
        {
            return [];
        }

        var items = new List<TripSelectionItem>();
        foreach (var tripId in tripIds)
        {
            var trip = _unsavedTrips.GetValueOrDefault(Path.Combine(_repository.RootPath, tripId))
                       ?? _repository.LoadTrip(tripId, attempts: 1);
            if (trip is null)
            {
                // Ocupada neste instante: mantém o que a lista já mostrava
                var known = _viewModel.TripSelectionItems.FirstOrDefault(item => item.Id == tripId);
                if (known is not null)
                {
                    items.Add(new TripSelectionItem(tripId, known.Title, known.Year, known.DateLabel, config.FavoriteTrips.Contains(tripId)));
                }
                continue;
            }

            var year = trip.StartDate?.Year ?? 0;
            if (year == 0 && trip.EndDate is not null)
            {
                year = trip.EndDate.Value.Year;
            }

            if (year == 0)
            {
                year = 9999;
            }

            var dateLabel = BuildSelectionDateLabel(trip);
            items.Add(new TripSelectionItem(
                tripId,
                trip.Title,
                year,
                dateLabel,
                config.FavoriteTrips.Contains(tripId)));
        }

        return items;
    }

    private static string BuildSelectionDateLabel(Trip trip)
    {
        if (trip.StartDate is not null && trip.EndDate is not null)
        {
            return $"{trip.StartDate:dd MMM yyyy} - {trip.EndDate:dd MMM yyyy}";
        }

        return "Datas a definir";
    }

    private string CreateUniqueTripId(string title, string startDate)
    {
        var baseId = BuildTripIdBase(title, startDate);
        var id = baseId;
        var suffix = 2;
        while (_repository is not null && Directory.Exists(Path.Combine(_repository.RootPath, id)))
        {
            id = $"{baseId}-{suffix}";
            suffix++;
        }

        return id;
    }

    private static string BuildTripIdBase(string title, string startDate)
    {
        var slug = Slugify(title);
        var date = DateOnly.TryParse(startDate, CultureInfo.InvariantCulture, out var parsedDate)
            ? parsedDate
            : DateOnly.FromDateTime(DateTime.Today);

        return $"{date:yyyy-MM}-{slug}";
    }

    private void PopulateTripDetailsPanel()
    {
        if (_viewModel.CurrentTrip is null)
        {
            return;
        }

        var draft = TripDetailsWindow.FromTrip(_viewModel.CurrentTrip);
        TripDetailsTitleBox.Text = draft.Title;
        TripDetailsStartDatePicker.SelectedDate = ParseDraftDate(draft.StartDate);
        TripDetailsEndDateLabel.Text = ComputeEndDateLabel();
        TripDetailsPeopleBox.Text = draft.People.ToString(CultureInfo.InvariantCulture);
        TripDetailsCurrencyBox.Text = draft.BaseCurrency;
        TripDetailsRateDecimalDigitsBox.Text = (_viewModel.CurrentTrip?.RateDecimalDigits ?? 2).ToString(CultureInfo.InvariantCulture);
        TripDetailsSlotsPerDayBox.Text = (_viewModel.CurrentTrip?.ItinerarySlotsPerDay ?? 16).ToString(CultureInfo.InvariantCulture);
        TripDetailsGridCheckBox.IsChecked = _viewModel.CurrentTrip?.ShowItineraryGrid ?? false;
        TripDetailsPathBox.Text = _viewModel.TripPath;
        TripDetailsErrorText.Visibility = Visibility.Collapsed;
    }

    private DateOnly? ComputeEndDate()
    {
        var start = _viewModel.CurrentTrip?.StartDate;
        var count = _viewModel.Itinerary.Count;
        return start.HasValue && count > 0 ? start.Value.AddDays(count - 1) : start;
    }

    private string ComputeEndDateLabel()
    {
        var d = ComputeEndDate();
        return d.HasValue ? d.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : "—";
    }

    private TripDetailsDraft BuildTripDetailsDraft()
    {
        return new TripDetailsDraft
        {
            Id = _viewModel.CurrentTrip?.Id ?? "",
            Title = TripDetailsTitleBox.Text.Trim(),
            StartDate = FormatDraftDate(TripDetailsStartDatePicker.SelectedDate),
            EndDate = ComputeEndDate()?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "",
            People = int.TryParse(TripDetailsPeopleBox.Text, CultureInfo.InvariantCulture, out var people) ? people : 0,
            BaseCurrency = string.IsNullOrWhiteSpace(TripDetailsCurrencyBox.Text) ? "BRL" : TripDetailsCurrencyBox.Text.Trim().ToUpperInvariant(),
            RateDecimalDigits = int.TryParse(TripDetailsRateDecimalDigitsBox.Text, CultureInfo.InvariantCulture, out var rdd) ? Math.Clamp(rdd, 0, 8) : 2,
            ItinerarySlotsPerDay = int.TryParse(TripDetailsSlotsPerDayBox.Text, CultureInfo.InvariantCulture, out var spd) ? Math.Clamp(spd, 4, 64) : 16,
            MyMapsUrl = _viewModel.CurrentTrip?.MyMapsUrl
        };
    }

    private bool ValidateTripDetailsDraft(TripDetailsDraft draft)
    {
        if (string.IsNullOrWhiteSpace(draft.Title))
        {
            ShowTripDetailsError("Informe o nome da viagem.");
            return false;
        }

        if (!ValidateDatePicker(TripDetailsStartDatePicker, "data inicial"))
        {
            return false;
        }

        if (draft.People < 1)
        {
            ShowTripDetailsError("Informe uma quantidade válida de pessoas.");
            return false;
        }

        TripDetailsErrorText.Visibility = Visibility.Collapsed;
        return true;
    }

    private void ShowTripDetailsError(string message)
    {
        TripDetailsErrorText.Text = message;
        TripDetailsErrorText.Visibility = Visibility.Visible;
    }

    private static void ApplyDraftToTrip(TripDetailsDraft draft, Trip trip)
    {
        trip.Title = draft.Title;
        trip.StartDate = DateOnly.TryParse(draft.StartDate, CultureInfo.InvariantCulture, out var startDate) ? startDate : null;
        trip.EndDate = DateOnly.TryParse(draft.EndDate, CultureInfo.InvariantCulture, out var endDate) ? endDate : null;
        trip.People = draft.People;
        trip.BaseCurrency = draft.BaseCurrency;
        trip.RateDecimalDigits = draft.RateDecimalDigits;
        trip.ItinerarySlotsPerDay = draft.ItinerarySlotsPerDay;
        trip.MyMapsUrl = draft.MyMapsUrl;
    }

    private bool ValidateDatePicker(DatePicker picker, string label)
    {
        if (!string.IsNullOrWhiteSpace(picker.Text) && picker.SelectedDate is null)
        {
            ShowTripDetailsError($"Selecione uma {label} válida.");
            return false;
        }

        return true;
    }

    private static DateTime? ParseDraftDate(string value)
    {
        return DateOnly.TryParse(value, CultureInfo.InvariantCulture, out var date)
            ? date.ToDateTime(TimeOnly.MinValue)
            : null;
    }

    private static string FormatDraftDate(DateTime? value)
    {
        return value is null
            ? ""
            : DateOnly.FromDateTime(value.Value).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static string Slugify(string value)
    {
        var normalized = value.Trim().ToLowerInvariant()
            .Replace("á", "a").Replace("à", "a").Replace("ã", "a").Replace("â", "a")
            .Replace("é", "e").Replace("ê", "e")
            .Replace("í", "i")
            .Replace("ó", "o").Replace("õ", "o").Replace("ô", "o")
            .Replace("ú", "u")
            .Replace("ç", "c");
        normalized = Regex.Replace(normalized, @"[^a-z0-9]+", "-").Trim('-');
        return string.IsNullOrWhiteSpace(normalized) ? $"viagem-{DateTime.Now:yyyyMMddHHmmss}" : normalized;
    }

    private static string FindWorkspaceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "config.json")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return Directory.GetCurrentDirectory();
    }
}

public sealed class BudgetPieChart : FrameworkElement
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IEnumerable),
        typeof(BudgetPieChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnItemsSourceChanged));

    private INotifyCollectionChanged? _observableItemsSource;

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var chart = (BudgetPieChart)d;
        if (chart._observableItemsSource is not null)
        {
            chart._observableItemsSource.CollectionChanged -= chart.ItemsSource_CollectionChanged;
        }

        chart._observableItemsSource = e.NewValue as INotifyCollectionChanged;
        if (chart._observableItemsSource is not null)
        {
            chart._observableItemsSource.CollectionChanged += chart.ItemsSource_CollectionChanged;
        }

        chart.InvalidateVisual();
    }

    private void ItemsSource_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var categories = ItemsSource?.OfType<BudgetCategoryViewModel>().Where(category => category.Total > 0).ToList() ?? [];
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0)
        {
            return;
        }

        var center = new System.Windows.Point(ActualWidth / 2, ActualHeight / 2);
        var radius = (size / 2) - 3;
        var total = categories.Sum(category => category.Total);
        if (total <= 0)
        {
            drawingContext.DrawEllipse(new SolidColorBrush(System.Windows.Media.Color.FromRgb(232, 226, 215)), null, center, radius, radius);
            return;
        }

        var startAngle = -90d;
        foreach (var category in categories)
        {
            var sweepAngle = Math.Max(0.2, (double)(category.Total / total) * 360d);
            DrawSlice(drawingContext, center, radius, startAngle, sweepAngle, ParseBrush(category.Color));
            startAngle += sweepAngle;
        }

        drawingContext.DrawEllipse(System.Windows.Media.Brushes.White, null, center, radius * 0.48, radius * 0.48);
    }

    private static void DrawSlice(DrawingContext drawingContext, System.Windows.Point center, double radius, double startAngle, double sweepAngle, System.Windows.Media.Brush brush)
    {
        var start = PointOnCircle(center, radius, startAngle);
        var end = PointOnCircle(center, radius, startAngle + sweepAngle);
        var figure = new PathFigure { StartPoint = center, IsClosed = true, IsFilled = true };
        figure.Segments.Add(new LineSegment(start, true));
        figure.Segments.Add(new ArcSegment(
            end,
            new System.Windows.Size(radius, radius),
            0,
            sweepAngle > 180,
            SweepDirection.Clockwise,
            true));

        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        drawingContext.DrawGeometry(brush, new System.Windows.Media.Pen(System.Windows.Media.Brushes.White, 1.5), geometry);
    }

    private static System.Windows.Point PointOnCircle(System.Windows.Point center, double radius, double angle)
    {
        var radians = angle * Math.PI / 180d;
        return new System.Windows.Point(center.X + (Math.Cos(radians) * radius), center.Y + (Math.Sin(radians) * radius));
    }

    private static System.Windows.Media.Brush ParseBrush(string color)
    {
        try
        {
            return (System.Windows.Media.Brush)new BrushConverter().ConvertFromString(color)!;
        }
        catch (FormatException)
        {
            return new SolidColorBrush(System.Windows.Media.Color.FromRgb(15, 118, 110));
        }
    }
}

public sealed class LocalSettings
{
    public string? RepositoryPath { get; set; }
    public bool IsSidebarCollapsed { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public string? WindowState { get; set; }

    private static string SettingsPath
    {
        get
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "UltraViagem");
            Directory.CreateDirectory(directory);
            return Path.Combine(directory, "settings.json");
        }
    }

    public static LocalSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            return new LocalSettings();
        }

        var json = File.ReadAllText(SettingsPath);
        return JsonSerializer.Deserialize<LocalSettings>(json) ?? new LocalSettings();
    }

    public static void Save(LocalSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(SettingsPath, json);
    }
}
