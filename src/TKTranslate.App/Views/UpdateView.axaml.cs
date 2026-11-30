using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using TKCode.Arc;
using TKTranslate.Updates;

namespace TKTranslate.Views;

public partial class UpdateView : UserControl
{
    public UpdateView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is UpdateService updates)
        {
            Notes.Text = updates.ReleaseNotes;
        }
    }
}

/// <summary>The "new version" dialog: release notes, then update and restart (or open the release page).</summary>
public sealed class UpdateDialog : Dialog
{
    private readonly UpdateService _updates;
    private readonly TKCode.Arc.Button _primary;
    private readonly TKCode.Arc.Button _later;

    public UpdateDialog(UpdateService updates)
    {
        _updates = updates;
        Title = "发现新版本";
        Size = ControlSize.Large;
        Content = new UpdateView { DataContext = updates };

        _later = new TKCode.Arc.Button { Content = "稍后", Variant = ButtonVariant.Secondary };
        _later.Click += (_, _) =>
        {
            _updates.CancelDownload();
            Close();
        };
        _primary = new TKCode.Arc.Button { Variant = ButtonVariant.Primary };
        _primary.Click += async (_, _) => await OnPrimaryAsync();
        Actions = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Children = { _later, _primary },
        };
        Refresh();
        _updates.PropertyChanged += OnUpdatesChanged;
    }

    protected override Type StyleKeyOverride => typeof(Dialog);

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _updates.PropertyChanged -= OnUpdatesChanged;
    }

    private void OnUpdatesChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        _primary.Content = _updates.CanInstallInPlace ? "更新并重启" : "前往下载";
        _primary.IsEnabled = !_updates.IsBusy;
        _primary.IsLoading = _updates.State is UpdateState.Downloading or UpdateState.Installing;
        _later.Content = _updates.State == UpdateState.Downloading ? "取消" : "稍后";
    }

    private async Task OnPrimaryAsync()
    {
        if (_updates.CanInstallInPlace)
        {
            await _updates.InstallAsync();
            return;
        }
        if (TopLevel.GetTopLevel((Visual)Content!) is { } top)
        {
            await top.Launcher.LaunchUriAsync(new Uri(_updates.ReleaseUrl));
        }
        Close();
    }
}
