using BetterBarApp.Models;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;
public class ClipboardHistoryTests
{
    [Fact]
    public void NewestFirstDeduplicatedAndBounded()
    {
        var b = new ClipboardHistoryBuffer();
        b.Remember("one",2); b.Remember("two",2); b.Remember("one",2);
        Assert.Equal(new[]{"one","two"},b.Entries);
        b.Remember("three",2);
        Assert.Equal(new[]{"three","one"},b.Entries);
        b.Trim(1); Assert.Single(b.Entries);
        b.Clear(); Assert.Empty(b.Entries);
    }
    [Fact]
    public void PreviewNeverChangesStoredText()
    {
        var b = new ClipboardHistoryBuffer();
        var value = "line 1\r\nline 2\tend";
        b.Remember(value,10);
        Assert.Equal("line 1 line 2 end",ClipboardHistoryBuffer.Preview(value));
        Assert.Equal(value,Assert.Single(b.Entries));
        b.Remember(new string('x',ClipboardHistoryBuffer.MaxTextLength+1),10);
        Assert.Single(b.Entries);
        Assert.EndsWith("…",ClipboardHistoryBuffer.Preview(new string('x',300)));
    }
    [Fact]
    public void SettingsCloneAndRegistry()
    {
        var item = Assert.IsType<ClipboardItem>(ItemTypeRegistry.Types.Single(x=>x.Key==ItemTypes.Clipboard).Factory());
        item.HistoryLimit=25; item.ButtonSize=30; item.ClipSize=90; item.ExpandedSize=200;
        var clone=Assert.IsType<ClipboardItem>(SettingsService.CloneItem(item));
        Assert.Equal(25,clone.HistoryLimit); Assert.Equal(30,clone.ButtonSize);
        Assert.Equal(90,clone.ClipSize); Assert.Equal(200,clone.ExpandedSize);
    }
}
