using System;
using System.Globalization;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.71 授权日期判定守卫（判定式与历史完全一致，只识别“系统时间不可信”避免误判到期）。
    ///   历史判定式：到期日 &gt; 今天 &amp;&amp; 起始日 &lt;= 今天 &amp;&amp; 上次运行日 &lt;= 今天。
    ///   现场开机时 BIOS 时钟跑偏（夜间断电/CMOS 电池弱）会让“起始日/上次运行日”落到未来，
    ///   或“今天”落到不合理年份，从而把未到期误判成到期。
    ///   本类只把“时间不可信”标记出来供上层延后复判；真到期（到期日 &lt;= 今天）一律不宽限，避免绕过。
    /// </summary>
    public static class AuthClockGuard
    {
        public const int MinSaneYear = 2015;
        public const int MaxSaneYear = 2037;

        /// <summary>ch:今天是否落在合理年份范围（防止 CMOS 掉电把系统时间跳到 1970/2099 等）。</summary>
        public static bool SystemDateLooksSane(int oaDay)
        {
            try
            {
                int year = DateTime.FromOADate(oaDay).Year;
                return year >= MinSaneYear && year <= MaxSaneYear;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>ch:授权是否通过（与历史判定式逐项一致）。</summary>
        public static bool IsPass(int expiryOa, int startOa, int lastRunOa, int nowOa)
        {
            return expiryOa > nowOa && startOa <= nowOa && lastRunOa <= nowOa;
        }

        /// <summary>
        /// ch:系统时间是否不可信：
        ///   - 今天年份不合理 → 不可信；
        ///   - 真到期（到期日 &lt;= 今天）→ 不是“时间不可信”，按真到期处理；
        ///   - 到期日仍大于今天，但起始日/上次运行日落到今天之后 → 系统时间被往回拨过，不可信。
        /// </summary>
        public static bool ClockLooksUnreliable(int expiryOa, int startOa, int lastRunOa, int nowOa)
        {
            if (!SystemDateLooksSane(nowOa)) return true;
            if (expiryOa <= nowOa) return false;
            return lastRunOa > nowOa || startOa > nowOa;
        }

        /// <summary>
        /// ch:安全推进“上次运行日”：数据缺失/时间不可信/上次运行日不合理时不推进；
        ///   最多推进到 上次运行日+1，避免系统时间偶发超前时把未来日期写死。
        /// </summary>
        public static int? NextLastRunDay(int expiryOa, int startOa, int lastRunOa, int nowOa,
            bool dataMissing, bool clockUnreliable)
        {
            if (dataMissing || clockUnreliable) return null;
            if (lastRunOa <= 0 || lastRunOa > nowOa) return null;
            return Math.Min(nowOa, lastRunOa + 1);
        }

        /// <summary>ch:OADate 转 yyyy-MM-dd 文本，异常返回 "?"。</summary>
        public static string DateText(int oaDay)
        {
            try
            {
                return DateTime.FromOADate(oaDay).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            catch
            {
                return "?";
            }
        }
    }
}
