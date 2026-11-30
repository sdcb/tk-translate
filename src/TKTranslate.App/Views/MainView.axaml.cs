using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using TKCode.Arc;
using TKTranslate.Platform;
using TKTranslate.Settings;
using TKTranslate.Updates;
using TKTranslate.ViewModels;

namespace TKTranslate.Views;

public partial class MainView : UserControl, ITranslationOutput, IShellInteraction
{
    private MainViewModel? _vm;
    private bool _hasDocument;

    public MainView()
    {
        InitializeComponent();
        InputHost.SizeChanged += (_, e) => InputBox.FrameHeight = Math.Max(60, e.NewSize.Height);
        InputBox.AddHandler(KeyDownEvent, OnInputKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, OnViewKeyDown, RoutingStrategies.Tunnel);

        var settings = AppSettings.Current;
        Columns.Sizes = settings.ColumnSizes is { Count: 2 } columns ? columns : [26, 74];
        Rows.Sizes = settings.RowSizes is { Count: 2 } rows ? rows : [36, 64];
        // LayoutChanged bubbles: the inner group's event also reaches the outer group, so check the source.
        Columns.LayoutChanged += (_, e) =>
        {
            if (e.Source == Columns)
            {
                settings.ColumnSizes = [.. e.Sizes];
                settings.Save();
            }
        };
        Rows.LayoutChanged += (_, e) =>
        {
            if (e.Source == Rows)
            {
                settings.RowSizes = [.. e.Sizes];
                settings.Save();
            }
        };
        UpdatePlaceholder();

        MobileBar.IsVisible = AppPlatform.IsMobile;
        SizeChanged += (_, e) => ApplyWidth(e.NewSize.Width);
    }

    /// <summary>Narrow (a phone, portrait): the history leaves its column for a drawer, and secondary text hides.</summary>
    public const double NarrowWidth = 720;

    private bool? _narrow;

    private void ApplyWidth(double width)
    {
        var narrow = width < NarrowWidth;
        if (narrow == _narrow)
        {
            return;
        }
        _narrow = narrow;
        HistoryPane.IsCollapsed = narrow;
        HistoryButton.IsVisible = narrow;
        Classes.Set("narrow", narrow);
        if (!narrow)
        {
            HistoryDrawer.IsOpen = false;
        }
    }

    private HistoryPanel? _historyInDrawer;

    private void OnOpenHistory(object? sender, RoutedEventArgs e)
    {
        if (_historyInDrawer is null)
        {
            // Made on first use with the view model set up front: the drawer hosts it in the overlay layer.
            _historyInDrawer = new HistoryPanel { DataContext = _vm, Margin = new Thickness(4, 12, 4, 4) };
            _historyInDrawer.ItemChosen += (_, _) => HistoryDrawer.IsOpen = false;
            HistoryDrawer.Content = _historyInDrawer;
        }
        HistoryDrawer.IsOpen = true;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.Output = null;
            _vm.Shell = null;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
            _vm.Updates.PropertyChanged -= OnUpdatesPropertyChanged;
        }
        _vm = DataContext as MainViewModel;
        if (_vm is not null)
        {
            _vm.Output = this;
            _vm.Shell = this;
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            _vm.Updates.PropertyChanged += OnUpdatesPropertyChanged;
        }
    }

    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        InputBox.Focus();
        if (_vm is { NeedsSetup: true })
        {
            // First launch: nothing to translate with yet.
            await Task.Delay(400);
            await OpenSettingsAsync();
        }
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsBusy) or nameof(MainViewModel.IsThinking))
        {
            UpdatePlaceholder();
        }
    }

    private string? _announcedVersion;

    /// <summary>A new version found by the periodic check is announced once with a toast.</summary>
    private void OnUpdatesPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(UpdateService.State) || sender is not UpdateService { State: UpdateState.Available } updates)
        {
            return;
        }
        if (updates.LatestVersionText is not { } version || version == _announcedVersion)
        {
            return;
        }
        _announcedVersion = version;
        Toast.Show(this, $"发现新版本 {version}", ToastKind.Info, "可以一键更新并重启。",
            action: new ToastAction("查看", id => { _ = OpenUpdateAsync(); }), duration: TimeSpan.FromSeconds(10));
    }

    private void UpdatePlaceholder()
    {
        var busy = _vm?.IsBusy ?? false;
        Placeholder.IsVisible = !busy && !_hasDocument;
        // While a thinking model reasons, the reasoning panel stands in for the (still empty) answer.
        OutputView.IsVisible = !(_vm?.IsThinking ?? false);
    }

    // ---- Keyboard ------------------------------------------------------------------------------------------------

    private void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            if (_vm is { IsBusy: false } vm && vm.TranslateOrStopCommand.CanExecute(null))
            {
                vm.TranslateOrStopCommand.Execute(null);
            }
        }
    }

    private void OnViewKeyDown(object? sender, KeyEventArgs e)
    {
        if (_vm is null)
        {
            return;
        }
        if (e.Key == Key.Escape && _vm.IsBusy)
        {
            e.Handled = true;
            _vm.StopCommand.Execute(null);
        }
        else if (e.Key == Key.OemComma && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            _ = OpenSettingsAsync();
        }
        else if (e.Key == Key.Delete && !_vm.IsBusy && _vm.SelectedHistory is not null &&
                 e.Source is Visual v && v.FindAncestorOfType<HistoryPanel>() is not null)
        {
            e.Handled = true;
            _vm.DeleteHistoryCommand.Execute(null);
        }
    }

    // ---- ITranslationOutput --------------------------------------------------------------------------------------

    public void BeginStream()
    {
        OutputView.Complete();
        OutputView.Text = string.Empty;
        ReasoningText.Text = string.Empty;
        _hasDocument = false;
        UpdatePlaceholder();
    }

    public void AppendReasoning(string text)
    {
        ReasoningText.Text += text;
        ReasoningScroll.ScrollToEnd();
    }

    public void AppendContent(string text)
    {
        if (!_hasDocument)
        {
            _hasDocument = true;
            ReasoningText.Text = string.Empty;
            UpdatePlaceholder();
        }
        OutputView.Append(text);
    }

    public void CompleteStream()
    {
        OutputView.Complete();
        UpdatePlaceholder();
    }

    public void ShowDocument(string markdown)
    {
        OutputView.Complete();
        OutputView.Text = markdown;
        ReasoningText.Text = string.Empty;
        _hasDocument = markdown.Length > 0;
        UpdatePlaceholder();
    }

    // ---- IShellInteraction ---------------------------------------------------------------------------------------

    public Task<bool> ConfirmAsync(string title, string description, string confirmText, bool danger) =>
        Dialog.ConfirmAsync(this, title, description, confirmText, "取消", danger);

    public void Notify(string title, string? description, bool error) =>
        Toast.Show(this, title, error ? ToastKind.Error : ToastKind.Success, description,
            duration: error ? TimeSpan.FromSeconds(8) : TimeSpan.FromSeconds(3));

    private bool _settingsOpen;
    private bool _updateOpen;

    public async Task OpenUpdateAsync()
    {
        if (_vm is null || _updateOpen || !_vm.Updates.IsUpdateAvailable)
        {
            return;
        }
        _updateOpen = true;
        try
        {
            await new UpdateDialog(_vm.Updates).ShowAsync(this);
        }
        finally
        {
            _updateOpen = false;
        }
    }

    public async Task OpenSettingsAsync()
    {
        if (_settingsOpen || _vm is { IsBusy: true })
        {
            return;
        }
        _settingsOpen = true;
        try
        {
            var vm = App.Services.GetRequiredService<SettingsViewModel>();
            var openUpdate = false;
            var dialog = new SettingsDialog(vm);
            vm.UpdateFound += (_, _) =>
            {
                openUpdate = true;
                dialog.Close();
            };
            await dialog.ShowAsync(this);
            if (openUpdate)
            {
                _settingsOpen = false;
                await OpenUpdateAsync();
            }
        }
        finally
        {
            _settingsOpen = false;
            InputBox.Focus();
        }
    }
}
