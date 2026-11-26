using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class Start11GestureTests
{
    [Theory]
    [InlineData(0x5B)]
    [InlineData(0x5C)]
    public void SoloWinOnlyEmitsOnRelease(int key)
    {
        var s = new Start11GestureState();
        Assert.Null(s.Observe(key,true,false,false,false));
        Assert.True(s.WinHeld);
        Assert.Null(s.Observe(key,true,false,false,false));
        Assert.Equal(Start11KeyIntent.WinTap,s.Observe(key,false,false,false,false));
        Assert.False(s.WinHeld);
    }

    [Theory]
    [InlineData(0x45)]
    [InlineData(0x44)]
    [InlineData(0x09)]
    public void WinChordNeverEmitsStartIntent(int key)
    {
        var s = new Start11GestureState();
        s.Observe(0x5B,true,false,false,false);
        Assert.Equal(Start11KeyIntent.Shortcut,s.Observe(key,true,false,false,false));
        Assert.True(s.ShortcutHeld);
        Assert.True(s.WinHeld);
        s.Observe(key,false,false,false,false);
        Assert.Equal(Start11KeyIntent.Shortcut,s.Observe(0x5B,false,false,false,false));
        Assert.False(s.ShortcutHeld);
        Assert.False(s.WinHeld);
    }

    [Theory]
    [InlineData(0x5B)]
    [InlineData(0x5C)]
    public void WinRHasDistinctReleaseAndDoesNotRepeat(int win)
    {
        var s = new Start11GestureState();
        Assert.Null(s.Observe(win,true,false,false,false));
        Assert.Equal(Start11KeyIntent.RunChord,s.Observe(0x52,true,false,false,false));
        Assert.Null(s.Observe(0x52,true,false,false,false));
        Assert.True(s.ShortcutHeld);
        Assert.Null(s.Observe(0x52,false,false,false,false));
        Assert.Equal(Start11KeyIntent.RunReleased,s.Observe(win,false,false,false,false));
        Assert.False(s.WinHeld);
    }

    [Fact]
    public void OtherKeyInvalidatesRunChord()
    {
        var s = new Start11GestureState();
        s.Observe(0x5B,true,false,false,false);
        Assert.Equal(Start11KeyIntent.RunChord,s.Observe(0x52,true,false,false,false));
        Assert.Equal(Start11KeyIntent.Shortcut,s.Observe(0x45,true,false,false,false));
        Assert.Equal(Start11KeyIntent.Shortcut,s.Observe(0x5B,false,false,false,false));
    }

    [Fact]
    public void CtrlEscapeOnlyEmitsOncePerPhysicalPress()
    {
        var s = new Start11GestureState();
        Assert.Equal(Start11KeyIntent.CtrlEscape,s.Observe(0x1B,true,true,false,false));
        Assert.Null(s.Observe(0x1B,true,true,false,false));
        Assert.Null(s.Observe(0x1B,false,true,false,false));
        Assert.Null(s.Observe(0x1B,true,true,true,false));
    }

    [Fact]
    public void ModifiedWinIsNotSolo()
    {
        var s = new Start11GestureState();
        Assert.Equal(Start11KeyIntent.Shortcut,s.Observe(0x5B,true,true,false,false));
        Assert.Equal(Start11KeyIntent.Shortcut,s.Observe(0x5B,false,true,false,false));
    }
}
