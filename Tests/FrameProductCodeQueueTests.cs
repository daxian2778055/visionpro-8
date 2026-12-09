using WindowsFormsApplication1;
using Xunit;

namespace VP8CamUnitTests;

/// <summary>
/// ch:v1.3.66 P1-1 产品码队列回归：
///   钉住“帧进入即认领、丢帧不得把旧码留给下一帧、连续帧不得抢编码、超时/取消/容量上限不得污染下一产品”。
/// </summary>
public class FrameProductCodeQueueTests
{
    [Fact]
    public void DroppedFrame_ClaimsOldCode_SoNextFrameGetsNextProduct()
    {
        var q = new FrameProductCodeQueue(5000, 8);
        q.Enqueue("A", 0);
        q.Enqueue("B", 1);

        // 触发 A 的帧进入回调后即使因检测忙被丢弃，也已认领并核销 A
        Assert.True(q.ClaimFrame(true, 10, out string droppedCode));
        Assert.Equal("A", droppedCode);

        Assert.True(q.ClaimFrame(true, 20, out string code));
        Assert.Equal("B", code);
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void ContinuousFrame_DoesNotConsumeTriggerCode()
    {
        var q = new FrameProductCodeQueue(5000, 8);
        q.Enqueue("A", 0);

        Assert.False(q.ClaimFrame(false, 10, out string code));
        Assert.Null(code);
        Assert.Equal(1, q.Count);

        Assert.True(q.ClaimFrame(true, 20, out code));
        Assert.Equal("A", code);
    }

    [Fact]
    public void ExpiredCode_IsNotAppliedToLaterProduct()
    {
        var q = new FrameProductCodeQueue(1000, 8);
        q.Enqueue("A", 0);

        Assert.False(q.ClaimFrame(true, 1000, out string code));
        Assert.Equal(0, q.Count);

        q.Enqueue("B", 1100);
        Assert.True(q.ClaimFrame(true, 1200, out code));
        Assert.Equal("B", code);
    }

    [Fact]
    public void CancelLatestMatching_RemovesOnlyMatchingPendingCode()
    {
        var q = new FrameProductCodeQueue(5000, 8);
        q.Enqueue("A", 0);
        q.Enqueue("B", 1);

        Assert.True(q.CancelLatestMatching("A"));
        Assert.True(q.ClaimFrame(true, 10, out string code));
        Assert.Equal("B", code);
        Assert.False(q.CancelLatestMatching("A"));
    }

    [Fact]
    public void Overflow_DiscardsOldestCode()
    {
        var q = new FrameProductCodeQueue(5000, 2);
        Assert.Equal(0, q.Enqueue("A", 0));
        Assert.Equal(0, q.Enqueue("B", 1));
        Assert.Equal(1, q.Enqueue("C", 2));

        Assert.True(q.ClaimFrame(true, 3, out string code));
        Assert.Equal("B", code);
        Assert.True(q.ClaimFrame(true, 4, out code));
        Assert.Equal("C", code);
    }

    [Fact]
    public void TickCountWrap_IsHandledByUncheckedAge()
    {
        var q = new FrameProductCodeQueue(2000, 8);
        int nearWrap = int.MaxValue - 500;
        q.Enqueue("A", nearWrap);

        // 模拟 Environment.TickCount 从 int.MaxValue 附近回绕到负数
        int wrapped = unchecked(nearWrap + 1000);
        Assert.True(q.ClaimFrame(true, wrapped, out string code));
        Assert.Equal("A", code);
    }
}
