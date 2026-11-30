using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TKTranslate.Core;

namespace TKTranslate.Services;

/// <summary>One saved translation. The JSON shape matches tinta-translate's history record (version 3).</summary>
public sealed class HistoryRecord
{
    public int Version { get; set; } = 3;
    public string Id { get; set; } = string.Empty;
    public string CreatedUtc { get; set; } = string.Empty;
    public string? Direction { get; set; }
    public string? InputMode { get; set; }
    public string? Model { get; set; }
    public string Source { get; set; } = string.Empty;
    public string ResultMarkdown { get; set; } = string.Empty;
    public HistoryStats? Stats { get; set; }

    [JsonIgnore]
    public DateTime CreatedLocal =>
        DateTime.TryParseExact(CreatedUtc, "yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc)
            ? utc.ToLocalTime()
            : DateTime.MinValue;

    [JsonIgnore]
    public TranslationMode? Mode => TranslationModes.FromKey(InputMode);
}

public sealed class HistoryStats
{
    public long? PromptTokens { get; set; }
    public long? CompletionTokens { get; set; }
    public long? PromptCacheHitTokens { get; set; }
    public long? PromptCacheMissTokens { get; set; }
    public long? ReasoningTokens { get; set; }
    public double? FirstOutputMs { get; set; }
    public double? FirstContentMs { get; set; }
    public double? FinishedMs { get; set; }

    public static HistoryStats From(TranslationStats s) => new()
    {
        PromptTokens = s.PromptTokens,
        CompletionTokens = s.CompletionTokens,
        PromptCacheHitTokens = s.PromptCacheHitTokens,
        PromptCacheMissTokens = s.PromptCacheMissTokens,
        ReasoningTokens = s.ReasoningTokens,
        FirstOutputMs = s.FirstOutputMs,
        FirstContentMs = s.FirstContentMs,
        FinishedMs = s.FinishedMs,
    };

    public TranslationStats ToStats() => new()
    {
        PromptTokens = PromptTokens,
        CompletionTokens = CompletionTokens,
        PromptCacheHitTokens = PromptCacheHitTokens,
        PromptCacheMissTokens = PromptCacheMissTokens,
        ReasoningTokens = ReasoningTokens,
        FirstOutputMs = FirstOutputMs,
        FirstContentMs = FirstContentMs,
        FinishedMs = FinishedMs,
    };
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(HistoryRecord))]
internal sealed partial class HistoryJsonContext : JsonSerializerContext
{
}

/// <summary>Filter by direction and by kind (term or text).</summary>
public enum HistoryDirectionFilter
{
    All,
    ZhToEn,
    ZhTermToEn,
    EnToZh,
    EnTermToZh,
}

/// <summary>
/// The translation history: UTF-8 JSONL, one record per line, appended after each translation. Kept in memory as
/// well (newest first); deleting one rewrites the file through a temporary file.
/// </summary>
public sealed class HistoryStore
{
    private static readonly UTF8Encoding s_utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private readonly Lock _lock = new();
    private readonly string _path;
    private readonly List<HistoryRecord> _records = [];
    private int _sequence;

    public HistoryStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.DataDirectory, "history.jsonl");
        Load();
    }

    public string FilePath => _path;

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }
        foreach (var line in File.ReadLines(_path, s_utf8))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            try
            {
                if (JsonSerializer.Deserialize(line, HistoryJsonContext.Default.HistoryRecord) is { Id.Length: > 0 } record)
                {
                    _records.Add(record);
                }
            }
            catch (JsonException)
            {
                // Skip a damaged line; the rest of the history stays readable.
            }
        }
        _records.Reverse();
    }

    /// <summary>All records, newest first (a snapshot).</summary>
    public IReadOnlyList<HistoryRecord> All
    {
        get
        {
            lock (_lock)
            {
                return _records.ToArray();
            }
        }
    }

    public HistoryRecord Add(string source, string resultMarkdown, TranslationMode mode, string? model, TranslationStats stats)
    {
        var now = DateTime.UtcNow;
        var record = new HistoryRecord
        {
            Id = $"{now.ToFileTimeUtc()}-{Interlocked.Increment(ref _sequence):x8}",
            CreatedUtc = now.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            Direction = mode.Direction(),
            InputMode = mode.Key(),
            Model = model,
            Source = source,
            ResultMarkdown = resultMarkdown,
            Stats = HistoryStats.From(stats),
        };
        var line = JsonSerializer.Serialize(record, HistoryJsonContext.Default.HistoryRecord);
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var prefix = NeedsNewLine() ? "\n" : string.Empty;
            File.AppendAllText(_path, prefix + line + "\n", s_utf8);
            _records.Insert(0, record);
        }
        return record;
    }

    public void Delete(string id)
    {
        lock (_lock)
        {
            if (_records.RemoveAll(r => r.Id == id) == 0)
            {
                return;
            }
            Rewrite();
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _records.Clear();
            Rewrite();
        }
    }

    public IReadOnlyList<HistoryRecord> Search(string? query, HistoryDirectionFilter direction, DateTime? localDate)
    {
        var q = query?.Trim() ?? string.Empty;
        var result = new List<HistoryRecord>();
        foreach (var r in All)
        {
            if (!MatchesDirection(r, direction))
            {
                continue;
            }
            if (localDate is { } d && r.CreatedLocal.Date != d.Date)
            {
                continue;
            }
            if (q.Length > 0 &&
                !r.Source.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !r.ResultMarkdown.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            result.Add(r);
        }
        return result;
    }

    private static bool MatchesDirection(HistoryRecord r, HistoryDirectionFilter filter)
    {
        if (filter == HistoryDirectionFilter.All)
        {
            return true;
        }
        var zh = filter is HistoryDirectionFilter.ZhToEn or HistoryDirectionFilter.ZhTermToEn;
        if (r.Direction != (zh ? "ZH→EN" : "EN→ZH"))
        {
            return false;
        }
        // A record without a mode matches both the text and term filter of its direction.
        if (r.Mode is not { } mode)
        {
            return true;
        }
        var wantTerm = filter is HistoryDirectionFilter.ZhTermToEn or HistoryDirectionFilter.EnTermToZh;
        return mode.IsTerm() == wantTerm;
    }

    private bool NeedsNewLine()
    {
        var info = new FileInfo(_path);
        if (!info.Exists || info.Length == 0)
        {
            return false;
        }
        using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() != '\n';
    }

    private void Rewrite()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var temporary = $"{_path}.tmp.{Environment.ProcessId}";
        using (var writer = new StreamWriter(temporary, false, s_utf8))
        {
            for (var i = _records.Count - 1; i >= 0; i--)
            {
                writer.Write(JsonSerializer.Serialize(_records[i], HistoryJsonContext.Default.HistoryRecord));
                writer.Write('\n');
            }
        }
        File.Move(temporary, _path, overwrite: true);
    }
}
