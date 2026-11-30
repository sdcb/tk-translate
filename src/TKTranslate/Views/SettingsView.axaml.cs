using Avalonia.Controls;
using Avalonia.Input;
using TKCode.Arc;
using TKTranslate.ViewModels;

namespace TKTranslate.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private void OnChipTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: ProviderEditItem item } && DataContext is SettingsViewModel vm)
        {
            vm.SelectCommand.Execute(item);
        }
    }
}

/// <summary>The settings in a dialog: Save validates first and keeps the dialog open on a problem.</summary>
public sealed class SettingsDialog : Dialog
{
    private readonly SettingsViewModel _vm;

    public SettingsDialog(SettingsViewModel vm)
    {
        _vm = vm;
        Title = "设置";
        Description = "配置 OpenAI 兼容的翻译服务。可以保存多个配置，并在标题栏切换。";
        Size = ControlSize.Large;
        Content = new SettingsView { DataContext = vm };

        var cancel = new TKCode.Arc.Button { Content = "取消", Variant = ButtonVariant.Secondary };
        cancel.Click += (_, _) => Close();
        var save = new TKCode.Arc.Button { Content = "保存", Variant = ButtonVariant.Primary };
        save.Click += (_, _) => OnSave();
        Actions = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Children = { cancel, save },
        };
    }

    protected override Type StyleKeyOverride => typeof(Dialog);

    private void OnSave()
    {
        string? error;
        try
        {
            error = _vm.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            error = "保存失败：" + e.Message;
        }
        if (error is not null)
        {
            Toast.Show((Avalonia.Visual)Content!, "无法保存", ToastKind.Error, error);
            return;
        }
        Close(true);
    }
}
