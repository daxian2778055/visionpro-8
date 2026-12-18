using System;
using WindowsFormsApplication1;
using Xunit;

namespace UnitTests
{
    /// <summary>
    /// ch:v1.3.71 通讯触发“返回值回写 + 锁存”纯逻辑回归：
    ///   钉住“读到非返回值才派发、派发一次后只重试回写、值回到返回值复位锁存、未运行不消费”的行为。
    /// </summary>
    public class CommTriggerRulesTests
    {
        [Fact]
        public void Decide_NotArmed_ReturnsNone_EvenWhenValueDiffers()
        {
            TriggerFeedbackAction action = CommTriggerFeedbackState.Decide(
                armed: false, feedbackEnabled: true, returnValueValid: true,
                valueEqualsReturn: false, latched: false);
            Assert.Equal(TriggerFeedbackAction.None, action);
        }

        [Fact]
        public void Decide_ValueEqualsReturn_ReturnsNone()
        {
            TriggerFeedbackAction action = CommTriggerFeedbackState.Decide(
                armed: true, feedbackEnabled: true, returnValueValid: true,
                valueEqualsReturn: true, latched: false);
            Assert.Equal(TriggerFeedbackAction.None, action);
        }

        [Fact]
        public void Decide_DisabledOrInvalidReturn_ReturnsNone()
        {
            Assert.Equal(TriggerFeedbackAction.None, CommTriggerFeedbackState.Decide(true, false, true, false, false));
            Assert.Equal(TriggerFeedbackAction.None, CommTriggerFeedbackState.Decide(true, true, false, false, false));
        }

        [Fact]
        public void Decide_ArmedAndNotLatched_DispatchesThenAck()
        {
            TriggerFeedbackAction action = CommTriggerFeedbackState.Decide(
                armed: true, feedbackEnabled: true, returnValueValid: true,
                valueEqualsReturn: false, latched: false);
            Assert.Equal(TriggerFeedbackAction.DispatchThenAck, action);
        }

        [Fact]
        public void Decide_ArmedAndLatched_OnlyRetriesAck()
        {
            // 回写失败场景：上一轮已派发拍照，本轮寄存器仍为 1，只重试回写 0，不能重复触发
            TriggerFeedbackAction action = CommTriggerFeedbackState.Decide(
                armed: true, feedbackEnabled: true, returnValueValid: true,
                valueEqualsReturn: false, latched: true);
            Assert.Equal(TriggerFeedbackAction.AckOnly, action);
        }

        [Fact]
        public void State_LatchLifecycle()
        {
            var state = new CommTriggerFeedbackState();
            Assert.False(state.IsLatched(1));

            state.MarkDispatched(1);
            Assert.True(state.IsLatched(1));
            Assert.False(state.IsLatched(2));

            state.Reset(1);
            Assert.False(state.IsLatched(1));

            state.MarkDispatched(1);
            state.MarkDispatched(8);
            state.ResetAll();
            Assert.False(state.IsLatched(1));
            Assert.False(state.IsLatched(8));
        }

        [Fact]
        public void State_OutOfRangeCamera_IsIgnored()
        {
            var state = new CommTriggerFeedbackState();
            state.MarkDispatched(0);
            state.MarkDispatched(11);
            state.Reset(0);
            state.Reset(11);
            Assert.False(state.IsLatched(0));
            Assert.False(state.IsLatched(11));
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("\0 1 \0", "1")]
        [InlineData("  0  ", "0")]
        public void Normalize_TrimsNulAndWhitespace(string input, string expected)
        {
            Assert.Equal(expected, CommTriggerFeedbackState.Normalize(input));
        }

        [Theory]
        [InlineData("int", "0", true)]
        [InlineData("int", "1", true)]
        [InlineData("int", "-32768", true)]
        [InlineData("int", "32768", false)]
        [InlineData("int", "abc", false)]
        [InlineData("int", "", false)]
        [InlineData("INT", " 0 ", true)]
        [InlineData("long", "0", true)]
        [InlineData("long", "2147483648", false)]
        [InlineData("float", "0.0", true)]
        [InlineData("float", "abc", false)]
        [InlineData("string", "0", false)]
        [InlineData("", "0", false)]
        [InlineData(null, "0", false)]
        public void IsValidReturnValue_ByChannelFormat(string format, string returnValue, bool expected)
        {
            Assert.Equal(expected, CommTriggerFeedbackState.IsValidReturnValue(format, returnValue));
        }
    }
}
