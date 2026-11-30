using TKTranslate.Core;
using TKTranslate.Services;

namespace TKTranslate.Tests;

public sealed class HistoryStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tktranslate-tests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_dir, "history.jsonl");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void AddReloadDeleteClear()
    {
        var store = new HistoryStore(FilePath);
        var stats = new TranslationStats { PromptTokens = 1, CompletionTokens = 2, FinishedMs = 10 };
        var a = store.Add("hello", "你好", TranslationMode.EnTerm, "m", stats);
        var b = store.Add("你好，世界", "Hello, world", TranslationMode.ZhText, "m", stats);
        Assert.NotEqual(a.Id, b.Id);

        var reloaded = new HistoryStore(FilePath);
        Assert.Equal([b.Id, a.Id], reloaded.All.Select(r => r.Id));
        Assert.Equal("en_term", reloaded.All[1].InputMode);
        Assert.Equal("EN→ZH", reloaded.All[1].Direction);
        Assert.Equal(2, reloaded.All[1].Stats!.CompletionTokens);

        var line = File.ReadAllLines(FilePath)[0];
        Assert.Contains("\"result_markdown\":", line);
        Assert.Contains("\"created_utc\":", line);

        reloaded.Delete(a.Id);
        Assert.Equal([b.Id], new HistoryStore(FilePath).All.Select(r => r.Id));

        reloaded.Clear();
        Assert.Empty(new HistoryStore(FilePath).All);
    }

    [Fact]
    public void SearchAndFilters()
    {
        var store = new HistoryStore(FilePath);
        var s = new TranslationStats();
        store.Add("apple", "苹果", TranslationMode.EnTerm, null, s);
        store.Add("I like apples.", "我喜欢苹果。", TranslationMode.EnText, null, s);
        store.Add("香蕉", "banana", TranslationMode.ZhTerm, null, s);

        Assert.Equal(2, store.Search("APPLE", HistoryDirectionFilter.All, null).Count);
        Assert.Single(store.Search("苹果", HistoryDirectionFilter.EnTermToZh, null));
        Assert.Single(store.Search(null, HistoryDirectionFilter.EnToZh, null)); // text only; the term has its own filter
        Assert.Single(store.Search(null, HistoryDirectionFilter.ZhTermToEn, null));
        Assert.Empty(store.Search(null, HistoryDirectionFilter.ZhToEn, null));
        Assert.Equal(3, store.Search(null, HistoryDirectionFilter.All, DateTime.Today).Count);
        Assert.Empty(store.Search(null, HistoryDirectionFilter.All, DateTime.Today.AddDays(-3)));
    }

    [Fact]
    public void ReadsTintaRecordsAndSkipsBadLines()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(FilePath,
            "{\"version\":3,\"id\":\"1-00000001\",\"created_utc\":\"2026-01-02 03:04:05Z\",\"direction\":\"ZH→EN\",\"input_mode\":\"zh_text\",\"model\":\"x\",\"source\":\"你好\",\"result_markdown\":\"Hi\",\"stats\":{\"reasoning_tokens\":null}}\n" +
            "not json\n" +
            "{\"version\":3,\"source\":\"no id\"}");
        var store = new HistoryStore(FilePath);
        var record = Assert.Single(store.All);
        Assert.Equal(TranslationMode.ZhText, record.Mode);

        store.Add("a", "b", TranslationMode.EnTerm, null, new TranslationStats());
        // The file had no trailing newline: the new record must start on its own line.
        Assert.Equal(2, new HistoryStore(FilePath).All.Count);
    }
}
