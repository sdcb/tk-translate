using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace TKTranslate.Tests;

public class FontTests
{
    [AvaloniaTheory]
    [InlineData('，')]
    [InlineData('。')]
    [InlineData('这')]
    public void Chinese_is_drawn_with_the_simplified_chinese_font(char ch)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Microsoft YaHei UI is a Windows font");
        // Shaped as the app draws it. Without the fallbacks an English Windows picks Yu Gothic (，。) and Microsoft JhengHei (这).
        var layout = new TextLayout(ch.ToString(), new Typeface(FontFamily.Default), 14, Brushes.Black);
        var run = Assert.IsType<ShapedTextRun>(layout.TextLines[0].TextRuns[0]);
        Assert.Equal("Microsoft YaHei UI", run.GlyphRun.GlyphTypeface.FamilyName);
    }
}