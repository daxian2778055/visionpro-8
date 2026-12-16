using System;
using System.Collections.Generic;
using System.Globalization;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.70 通讯配置页的一个通道键（供“存图设置-产品编号来源”下拉枚举与日志展示）。
    ///   三个通讯页（FormModbus / FormModbusRtu / FormOmron）各自把当前 fins_dic 的关键字段导出为本类型；
    ///   Protocol 用于运行时定位对应窗体，ChannelName 即该页 fins_dic 的通道键。
    /// </summary>
    public sealed class CommChannelInfo
    {
        public const int ProtocolFollowTrigger = 0;
        public const int ProtocolModbusTcp = 1;
        public const int ProtocolModbusRtu = 2;
        public const int ProtocolFins = 3;

        public int Protocol { get; private set; }
        public string ChannelName { get; private set; }
        public string Usage { get; private set; }
        public string Format { get; private set; }

        public CommChannelInfo(int protocol, string channelName, string usage, string format)
        {
            Protocol = protocol;
            ChannelName = channelName ?? "";
            Usage = usage ?? "";
            Format = format ?? "";
        }

        /// <summary>ch:下拉/日志里展示的来源名称，例如 “ModbusTCP / 产品码”。</summary>
        public string DisplayText
        {
            get { return FormatDisplay(Protocol, ChannelName); }
        }

        public static bool IsValidProtocol(int protocol)
        {
            return protocol >= ProtocolModbusTcp && protocol <= ProtocolFins;
        }

        public static string ProtocolDisplayName(int protocol)
        {
            switch (protocol)
            {
                case ProtocolModbusTcp: return "ModbusTCP";
                case ProtocolModbusRtu: return "ModbusRTU";
                case ProtocolFins: return "Fins";
                default: return "跟随触发值";
            }
        }

        public static string FormatDisplay(int protocol, string channelName)
        {
            if (!IsValidProtocol(protocol))
                return "跟随触发值（默认）";
            return ProtocolDisplayName(protocol) + " / " + (channelName ?? "");
        }
    }

    /// <summary>
    /// ch:v1.3.70 通讯通道最新值缓存（每协议窗体一个实例）。
    ///   轮询线程每轮读完通道后写入：成功写值+时间戳，失败标记 Failed；
    ///   Form1 触发时按“产品编号来源”配置读取，未配置/最近读取失败/过期/为空都返回失败，
    ///   由调用方跳过本帧定制存图并记日志（绝不使用旧值或触发输入兜底）。
    ///   线程安全：轮询线程写、通讯线程（可能同一线程）或检测线程读；时间使用 Environment.TickCount。
    /// </summary>
    public sealed class CommChannelValueCache
    {
        /// <summary>ch:缓存值最长可用年龄（毫秒）。轮询周期界面最大 2000ms，取 5000ms 覆盖一个完整周期并留余量。</summary>
        public const int DefaultMaxAgeMs = 5000;

        private sealed class Entry
        {
            public string Value;
            public int TimestampMs;
            public bool Failed;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>ch:本轮通道读取成功：记录最新值与时间，清除失败标记。</summary>
        public void UpdateSuccess(string channelName, string value, int nowMs)
        {
            if (string.IsNullOrEmpty(channelName)) return;
            lock (_sync)
            {
                Entry e;
                if (!_entries.TryGetValue(channelName, out e))
                {
                    e = new Entry();
                    _entries[channelName] = e;
                }
                e.Value = value ?? "";
                e.TimestampMs = nowMs;
                e.Failed = false;
            }
        }

        /// <summary>ch:本轮通道读取失败：立即标记失败并清值，触发时不能再拿上一轮旧值存图。</summary>
        public void MarkFailed(string channelName, int nowMs)
        {
            if (string.IsNullOrEmpty(channelName)) return;
            lock (_sync)
            {
                Entry e;
                if (!_entries.TryGetValue(channelName, out e))
                {
                    e = new Entry();
                    _entries[channelName] = e;
                }
                e.Value = "";
                e.TimestampMs = nowMs;
                e.Failed = true;
            }
        }

        /// <summary>
        /// ch:读取通道最新值。返回 false 时 reason 为可直接写入日志的原因；
        ///   返回 true 时 value 可能为空串，由调用方按“通道值为空”处理。
        /// </summary>
        public bool TryGetLatest(string channelName, int nowMs, int maxAgeMs, out string value, out string reason)
        {
            value = null;
            reason = "";
            if (string.IsNullOrEmpty(channelName))
            {
                reason = "通道未配置";
                return false;
            }
            if (maxAgeMs < 1) maxAgeMs = DefaultMaxAgeMs;

            lock (_sync)
            {
                Entry e;
                if (!_entries.TryGetValue(channelName, out e))
                {
                    reason = "通道尚无读取记录";
                    return false;
                }
                if (e.Failed)
                {
                    reason = "最近一次读取失败";
                    return false;
                }
                int age = unchecked(nowMs - e.TimestampMs);
                if (age < 0 || age > maxAgeMs)
                {
                    reason = "最近一次读取已过期(" + age.ToString(CultureInfo.InvariantCulture) + "ms)";
                    return false;
                }
                value = e.Value ?? "";
                return true;
            }
        }

        public void Clear()
        {
            lock (_sync) _entries.Clear();
        }
    }
}
