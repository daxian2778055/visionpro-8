using System;
using System.Collections.Generic;
using WindowsFormsApplication1;
using Xunit;

namespace VP8CamUnitTests;

/// <summary>
/// ch:v1.3.70 存图设置“产品编号来源”回归：
///   ① 通道展示名带协议前缀，协议编号非法回退“跟随触发值”；
///   ② 通道最新值缓存：成功/失败/过期/清空/空值语义，失败后绝不能再返回上一轮旧值；
///   ③ 存图配置 code_proto/code_ch 读写往返、旧配置默认跟随触发值、非法值回退。
/// </summary>
public class CommChannelInfoTests
{
    [Fact]
    public void FormatDisplay_IncludesProtocolPrefix()
    {
        Assert.Equal("ModbusTCP / 产品码", CommChannelInfo.FormatDisplay(CommChannelInfo.ProtocolModbusTcp, "产品码"));
        Assert.Equal("ModbusRTU / 产品码", CommChannelInfo.FormatDisplay(CommChannelInfo.ProtocolModbusRtu, "产品码"));
        Assert.Equal("Fins / 产品码", CommChannelInfo.FormatDisplay(CommChannelInfo.ProtocolFins, "产品码"));
        Assert.Equal("跟随触发值（默认）", CommChannelInfo.FormatDisplay(CommChannelInfo.ProtocolFollowTrigger, ""));

        Assert.True(CommChannelInfo.IsValidProtocol(1));
        Assert.True(CommChannelInfo.IsValidProtocol(2));
        Assert.True(CommChannelInfo.IsValidProtocol(3));
        Assert.False(CommChannelInfo.IsValidProtocol(0));
        Assert.False(CommChannelInfo.IsValidProtocol(4));

        CommChannelInfo info = new CommChannelInfo(CommChannelInfo.ProtocolFins, "产品码", "触发", "string");
        Assert.Equal("Fins / 产品码", info.DisplayText);
        Assert.Equal("触发", info.Usage);
        Assert.Equal("string", info.Format);
    }

    [Fact]
    public void Cache_ReturnsLatestSuccessfulValueWithinAge()
    {
        CommChannelValueCache cache = new CommChannelValueCache();

        Assert.False(cache.TryGetLatest("产品码", 1000, 5000, out string v, out string reason));
        Assert.Null(v);
        Assert.Contains("尚无读取记录", reason);

        cache.UpdateSuccess("产品码", "A001", 1000);
        Assert.True(cache.TryGetLatest("产品码", 1500, 5000, out v, out reason));
        Assert.Equal("A001", v);
        Assert.Equal("", reason);
    }

    [Fact]
    public void Cache_MarkFailed_BlocksOldValueUntilNextSuccess()
    {
        CommChannelValueCache cache = new CommChannelValueCache();
        cache.UpdateSuccess("产品码", "A001", 1000);
        cache.MarkFailed("产品码", 1010);

        Assert.False(cache.TryGetLatest("产品码", 1020, 5000, out string v, out string reason));
        Assert.Null(v);
        Assert.Contains("读取失败", reason);

        cache.UpdateSuccess("产品码", "A002", 1030);
        Assert.True(cache.TryGetLatest("产品码", 1040, 5000, out v, out reason));
        Assert.Equal("A002", v);
    }

    [Fact]
    public void Cache_ExpiredValue_IsRejectedAtBoundary()
    {
        CommChannelValueCache cache = new CommChannelValueCache();
        cache.UpdateSuccess("产品码", "A001", 1000);

        Assert.True(cache.TryGetLatest("产品码", 6000, 5000, out string v, out string reason));
        Assert.Equal("A001", v);

        Assert.False(cache.TryGetLatest("产品码", 6001, 5000, out v, out reason));
        Assert.Null(v);
        Assert.Contains("过期", reason);
    }

    [Fact]
    public void Cache_HandlesTickCountWraparound()
    {
        CommChannelValueCache cache = new CommChannelValueCache();
        int ts = int.MaxValue - 5;
        int now = unchecked(ts + 100); // 跨 TickCount 回绕后 100ms
        cache.UpdateSuccess("产品码", "A001", ts);
        Assert.True(cache.TryGetLatest("产品码", now, 5000, out string v, out string reason));
        Assert.Equal("A001", v);
    }

    [Fact]
    public void Cache_EmptyValue_IsReturnedForCallerToReject()
    {
        CommChannelValueCache cache = new CommChannelValueCache();
        cache.UpdateSuccess("产品码", "   ", 1000);
        Assert.True(cache.TryGetLatest("产品码", 1000, 5000, out string v, out string reason));
        Assert.Equal("   ", v);
    }

    [Fact]
    public void Cache_ClearAndMissingName()
    {
        CommChannelValueCache cache = new CommChannelValueCache();
        cache.UpdateSuccess("产品码", "A001", 1000);
        cache.Clear();
        Assert.False(cache.TryGetLatest("产品码", 1000, 5000, out string v, out string reason));
        Assert.Contains("尚无读取记录", reason);

        Assert.False(cache.TryGetLatest("", 1000, 5000, out v, out reason));
        Assert.Contains("未配置", reason);
    }

    [Fact]
    public void Settings_RoundTripProductCodeSource()
    {
        SaveImageSettings src = new SaveImageSettings();
        src.Cameras[3].ProductCodeProtocol = CommChannelInfo.ProtocolFins;
        src.Cameras[3].ProductCodeChannel = "产品编码";

        Dictionary<string, string> store = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        SaveImageSettingsStore.Save(src, (k, v) => store[k] = v);
        SaveImageSettings dst = SaveImageSettingsStore.Load(
            (k, d) => store.TryGetValue(k, out string v) ? v : d);

        Assert.Equal(CommChannelInfo.ProtocolFins, dst.Cameras[3].ProductCodeProtocol);
        Assert.Equal("产品编码", dst.Cameras[3].ProductCodeChannel);
        Assert.True(dst.Cameras[3].HasProductCodeSource);
        Assert.Equal(0, dst.Cameras[0].ProductCodeProtocol);
        Assert.Equal("", dst.Cameras[0].ProductCodeChannel);
        Assert.False(dst.Cameras[0].HasProductCodeSource);
    }

    [Fact]
    public void Settings_InvalidOrEmptyProductCodeSource_FallsBackToFollowTrigger()
    {
        Dictionary<string, string> store = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["cam1_code_proto"] = "99",
            ["cam1_code_ch"] = "产品编码",
            ["cam2_code_proto"] = "1",
            ["cam2_code_ch"] = "   ",
            ["cam3_code_proto"] = "abc",
            ["cam3_code_ch"] = "产品编码"
        };
        SaveImageSettings s = SaveImageSettingsStore.Load(
            (k, d) => store.TryGetValue(k, out string v) ? v : d);

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(0, s.Cameras[i].ProductCodeProtocol);
            Assert.Equal("", s.Cameras[i].ProductCodeChannel);
            Assert.False(s.Cameras[i].HasProductCodeSource);
        }
    }

    [Fact]
    public void Settings_CloneCopiesProductCodeSource()
    {
        SaveImageSettings s = new SaveImageSettings();
        s.Cameras[2].ProductCodeProtocol = CommChannelInfo.ProtocolModbusRtu;
        s.Cameras[2].ProductCodeChannel = "ch1";

        SaveImageSettings c = s.Clone();
        Assert.Equal(CommChannelInfo.ProtocolModbusRtu, c.Cameras[2].ProductCodeProtocol);
        Assert.Equal("ch1", c.Cameras[2].ProductCodeChannel);
        Assert.True(c.Cameras[2].HasProductCodeSource);

        // 克隆必须深拷贝：改副本不能影响原配置
        c.Cameras[2].ProductCodeChannel = "ch2";
        Assert.Equal("ch1", s.Cameras[2].ProductCodeChannel);
    }
}
