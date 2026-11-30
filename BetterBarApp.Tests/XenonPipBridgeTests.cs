using System.Text;
using System.Text.Json;
using BetterBarApp.Services;
using Xunit;

namespace BetterBarApp.Tests;

public sealed class XenonPipBridgeTests
{
    [Theory]
    [InlineData("chrome",true)]
    [InlineData("XENON",true)]
    [InlineData("msedge",false)]
    [InlineData("chrome-helper",false)]
    public void OnlyExpectedBrowserProcessNamesAreCandidates(string name,bool expected)
        =>Assert.Equal(expected,XenonPipBridge.IsCandidateProcess(name));

    [Fact]
    public void BrowserPidResolutionUsesUniqueProcessNotUniqueWindow()
    {
        Assert.Equal(7u,MediaIntegrations.ResolveNativeBrowserPid(new[]{(7u,false),(7u,false)}));
        Assert.Equal(7u,MediaIntegrations.ResolveNativeBrowserPid(new[]{(7u,true),(7u,true),(8u,false)}));
        Assert.Equal(0u,MediaIntegrations.ResolveNativeBrowserPid(new[]{(7u,true),(8u,true)}));
        Assert.Equal(0u,MediaIntegrations.ResolveNativeBrowserPid(new[]{(7u,false),(8u,false)}));
        Assert.Equal(0u,MediaIntegrations.ResolveNativeBrowserPid(Array.Empty<(uint,bool)>()));
    }

    [Fact]
    public void RequestIsBoundedAndEscapedAsSingleJsonLine()
    {
        var payload=XenonPipBridge.EncodeRequest("A \"quoted\" title\nwith newline")!;
        var line=Encoding.UTF8.GetString(payload);
        Assert.Equal(1,line.Count(c=>c=='\n'));
        using var doc=JsonDocument.Parse(line);
        Assert.Equal(1,doc.RootElement.GetProperty("version").GetInt32());
        Assert.Equal("enter-pip",doc.RootElement.GetProperty("action").GetString());
        Assert.Equal("A \"quoted\" title\nwith newline",doc.RootElement.GetProperty("title").GetString());
        Assert.Null(XenonPipBridge.EncodeRequest(""));
        Assert.Null(XenonPipBridge.EncodeRequest(new string('x',4096)));
        Assert.Equal("Xenon.NativePip.v1.42",XenonPipBridge.PipeName(42));
    }

    [Theory]
    [InlineData("{\"version\":1,\"status\":\"accepted\"}","Accepted")]
    [InlineData("{\"version\":1,\"status\":\"unavailable\"}","Unavailable")]
    [InlineData("{\"version\":1,\"status\":\"ambiguous\"}","Unavailable")]
    [InlineData("{\"version\":2,\"status\":\"accepted\"}","Indeterminate")]
    [InlineData("{\"status\":\"unavailable\"}","Indeterminate")]
    [InlineData("{\"version\":1,\"status\":\"unknown\"}","Indeterminate")]
    [InlineData("garbage","Indeterminate")]
    public void OnlyExplicitVersionedRejectionAllowsFallback(string reply,string expected)
        =>Assert.Equal(expected,XenonPipBridge.ParseResponse(reply).ToString());
}
