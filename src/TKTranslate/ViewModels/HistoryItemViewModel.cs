using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using TKTranslate.Core;
using TKTranslate.Services;

namespace TKTranslate.ViewModels;

/// <summary>One row of the history list.</summary>
public sealed partial class HistoryItemViewModel : ObservableObject
{
    public HistoryItemViewModel(HistoryRecord record)
    {
        Record = record;
        Preview = MakePreview(record.Source);
        Tag = record.Mode is { } mode
            ? (mode.IsChinese() ? "中 → 英" : "英 → 中") + (mode.IsTerm() ? " · 词" : string.Empty)
            : record.Direction ?? string.Empty;
        RefreshTime();
    }

    public HistoryRecord Record { get; }

    public string Preview { get; }

    public string Tag { get; }

    [ObservableProperty]
    private string _timeText = string.Empty;

    [ObservableProperty]
    private bool _isSelected;

    public void RefreshTime()
    {
        var created = Record.CreatedLocal;
        var age = DateTime.Now - created;
        TimeText = age switch
        {
            { TotalMinutes: < 1 } => "刚刚",
            { TotalHours: < 1 } => $"{(int)age.TotalMinutes} 分钟前",
            _ when created.Date == DateTime.Today => created.ToString("HH:mm", CultureInfo.InvariantCulture),
            _ when created.Date == DateTime.Today.AddDays(-1) => "昨天 " + created.ToString("HH:mm", CultureInfo.InvariantCulture),
            _ when created.Year == DateTime.Today.Year => created.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture),
            _ => created.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Whitespace runs collapsed to one space, cut at 159 characters (as tinta-translate does).</summary>
    private static string MakePreview(string source)
    {
        var sb = new StringBuilder(Math.Min(source.Length, 160));
        var space = false;
        foreach (var c in source)
        {
            if (char.IsWhiteSpace(c))
            {
                space = sb.Length > 0;
                continue;
            }
            if (space)
            {
                sb.Append(' ');
                space = false;
            }
            sb.Append(c);
            if (sb.Length >= 159)
            {
                sb.Append('…');
                break;
            }
        }
        return sb.ToString();
    }
}
