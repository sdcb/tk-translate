using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using TKTranslate.ViewModels;

namespace TKTranslate.Views;

public partial class HistoryPanel : UserControl
{
    public HistoryPanel()
    {
        InitializeComponent();
    }

    /// <summary>Raised after a row was chosen (the phone layout closes its drawer).</summary>
    public event EventHandler? ItemChosen;

    private void OnHistoryTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Avalonia.Controls.Button>(includeSelf: true) is not null)
        {
            return; // the row's delete button
        }
        if (sender is Control { DataContext: HistoryItemViewModel item } && DataContext is MainViewModel vm)
        {
            vm.SelectHistoryCommand.Execute(item);
            ItemChosen?.Invoke(this, EventArgs.Empty);
        }
    }
}
