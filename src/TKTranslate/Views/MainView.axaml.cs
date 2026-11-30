using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;
using TKCode.Arc;
using TKTranslate.Settings;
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
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null)
        {
            _vm.Output = null;
            _vm.Shell = null;
            _vm.PropertyChanged -= OnViewModelPropertyChanged;
        }
        _vm = DataContext as MainViewModel;
        if (_vm is not null)
        {
            _vm.Output = this;
            _vm.Shell = this;
            _vm.PropertyChanged += OnViewModelPropertyChanged;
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
                 e.Source is Visual v && v.FindAncestorOfType<ItemsControl>() == HistoryList)
        {
            e.Handled = true;
            _vm.DeleteHistoryCommand.Execute(null);
        }
    }

    private void OnHistoryTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Avalonia.Controls.Button>(includeSelf: true) is not null)
        {
            return; // the row's delete button
        }
        if (sender is Control { DataContext: HistoryItemViewModel item })
        {
            _vm?.SelectHistoryCommand.Execute(item);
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
            var dialog = new SettingsDialog(vm);
            await dialog.ShowAsync(this);
        }
        finally
        {
            _settingsOpen = false;
            InputBox.Focus();
        }
    }
}
