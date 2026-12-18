using System;
using WindowsFormsApplication1;
using Xunit;

namespace UnitTests
{
    /// <summary>
    /// ch:v1.3.71 授权日期判定守卫回归：钉住历史判定式不变、真到期不宽限、
    ///   系统时间跑偏/数据缺失只标记“时间不可信/数据缺失”供上层复判。
    /// </summary>
    public class AuthClockGuardTests
    {
        private static int Oa(int year, int month, int day)
        {
            return (int)new DateTime(year, month, day).ToOADate();
        }

        [Fact]
        public void SystemDateLooksSane_Boundaries()
        {
            Assert.False(AuthClockGuard.SystemDateLooksSane(Oa(2014, 12, 31)));
            Assert.True(AuthClockGuard.SystemDateLooksSane(Oa(2015, 1, 1)));
            Assert.True(AuthClockGuard.SystemDateLooksSane(Oa(2037, 12, 31)));
            Assert.False(AuthClockGuard.SystemDateLooksSane(Oa(2038, 1, 1)));
            Assert.False(AuthClockGuard.SystemDateLooksSane(int.MaxValue));
        }

        [Fact]
        public void IsPass_MatchesHistoricalFormula()
        {
            int now = Oa(2026, 12, 18);
            Assert.True(AuthClockGuard.IsPass(Oa(2029, 5, 28), Oa(2026, 9, 5), now, now));
            Assert.False(AuthClockGuard.IsPass(now, Oa(2026, 9, 5), now, now)); // 到期日 == 今天 → 到期
            Assert.False(AuthClockGuard.IsPass(Oa(2029, 5, 28), Oa(2026, 12, 19), now, now)); // 起始日在未来
            Assert.False(AuthClockGuard.IsPass(Oa(2029, 5, 28), Oa(2026, 9, 5), Oa(2026, 12, 19), now)); // 上次运行日在未来
            Assert.True(AuthClockGuard.IsPass(Oa(2029, 5, 28), now, now, now)); // 边界：起始/上次 == 今天
        }

        [Fact]
        public void ClockLooksUnreliable_InsaneSystemDate()
        {
            Assert.True(AuthClockGuard.ClockLooksUnreliable(Oa(2029, 5, 28), Oa(2026, 9, 5), Oa(2026, 12, 18), Oa(2000, 1, 1)));
        }

        [Fact]
        public void ClockLooksUnreliable_RealExpiry_IsNotUnreliable()
        {
            int now = Oa(2026, 12, 18);
            Assert.False(AuthClockGuard.ClockLooksUnreliable(now, Oa(2026, 9, 5), now, now));
            Assert.False(AuthClockGuard.ClockLooksUnreliable(Oa(2026, 12, 17), Oa(2026, 9, 5), now, now));
        }

        [Fact]
        public void ClockLooksUnreliable_ClockRolledBack_IsUnreliable()
        {
            int now = Oa(2026, 12, 17);
            // 上次运行日/起始日落到今天之后：说明系统时间被往回拨（如 BIOS 掉电），不是真到期
            Assert.True(AuthClockGuard.ClockLooksUnreliable(Oa(2029, 5, 28), Oa(2026, 9, 5), Oa(2026, 12, 18), now));
            Assert.True(AuthClockGuard.ClockLooksUnreliable(Oa(2029, 5, 28), Oa(2026, 12, 18), now, now));
        }

        [Fact]
        public void ClockLooksUnreliable_Normal_IsReliable()
        {
            int now = Oa(2026, 12, 18);
            Assert.False(AuthClockGuard.ClockLooksUnreliable(Oa(2029, 5, 28), Oa(2026, 9, 5), now, now));
        }

        [Fact]
        public void NextLastRunDay_SkipsWhenMissingOrUnreliable()
        {
            int now = Oa(2026, 12, 18);
            Assert.Null(AuthClockGuard.NextLastRunDay(Oa(2029, 5, 28), Oa(2026, 9, 5), now, now, true, false));
            Assert.Null(AuthClockGuard.NextLastRunDay(Oa(2029, 5, 28), Oa(2026, 9, 5), now, now, false, true));
            Assert.Null(AuthClockGuard.NextLastRunDay(Oa(2029, 5, 28), Oa(2026, 9, 5), 0, now, false, false));
            Assert.Null(AuthClockGuard.NextLastRunDay(Oa(2029, 5, 28), Oa(2026, 9, 5), now + 1, now, false, false));
        }

        [Fact]
        public void NextLastRunDay_AdvancesAtMostOneDayPerRun()
        {
            int now = Oa(2026, 12, 18);
            Assert.Equal(now, AuthClockGuard.NextLastRunDay(Oa(2029, 5, 28), Oa(2026, 9, 5), now, now, false, false));
            Assert.Equal(now - 4, AuthClockGuard.NextLastRunDay(Oa(2029, 5, 28), Oa(2026, 9, 5), now - 5, now, false, false));
        }

        [Fact]
        public void DateText_FormatsAndHandlesInvalid()
        {
            Assert.Equal("2026-12-18", AuthClockGuard.DateText(Oa(2026, 12, 18)));
            Assert.Equal("?", AuthClockGuard.DateText(int.MaxValue));
        }
    }
}
