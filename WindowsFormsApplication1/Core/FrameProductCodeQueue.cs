using System;
using System.Collections.Generic;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.66 P1-1 字符串触发产品编码队列（每相机一个实例）。
    ///   旧实现只存编码、不关心相机帧是否真的被接受：背压丢帧/限速丢帧后编码仍留在队列，
    ///   会被下一帧消费，导致 A 产品的图存进 B 产品目录。
    ///   本类约定：
    ///   ① 只有“触发拍照/通讯触发”模式的帧才消费编码，连续运行的普通帧不消费；
    ///   ② 一帧无论是被检测队列接受还是被丢弃，都必须恰好调用一次 TryAccept/DiscardFrame；
    ///   ③ 超过 TimeoutMs 仍未等到相机帧的编码自动作废，避免很早以前的编码污染后续产品；
    ///   ④ 队列有界，异常连续触发但无帧时丢弃最旧编码，防止内存无界增长。
    ///   线程安全：通讯轮询线程入队，SDK 回调线程消费；时间使用 Environment.TickCount
    ///   （测试可传入任意毫秒值），用 unchecked 差值处理 TickCount 回绕。
    /// </summary>
    public sealed class FrameProductCodeQueue
    {
        public const int DefaultTimeoutMs = 2000;
        public const int DefaultMaxPending = 8;

        private sealed class PendingCode
        {
            public string Code;
            public int EnqueuedMs;
        }

        private readonly object _sync = new object();
        private readonly Queue<PendingCode> _pending = new Queue<PendingCode>();
        private readonly int _timeoutMs;
        private readonly int _maxPending;

        public FrameProductCodeQueue(int timeoutMs = DefaultTimeoutMs, int maxPending = DefaultMaxPending)
        {
            if (timeoutMs < 1) timeoutMs = DefaultTimeoutMs;
            if (maxPending < 1) maxPending = DefaultMaxPending;
            _timeoutMs = timeoutMs;
            _maxPending = maxPending;
        }

        /// <summary>当前未消费编码数（含尚未清理的超时项）。</summary>
        public int Count
        {
            get { lock (_sync) return _pending.Count; }
        }

        /// <summary>
        /// 通讯线程在软触发前入队。返回本次因超时/容量上限作废的旧编码数量（供调用方记日志）。
        /// </summary>
        public int Enqueue(string code, int nowMs)
        {
            lock (_sync)
            {
                int discarded = PurgeExpiredLocked(nowMs);
                while (_pending.Count >= _maxPending)
                {
                    _pending.Dequeue();
                    discarded++;
                }
                _pending.Enqueue(new PendingCode
                {
                    Code = code ?? "",
                    EnqueuedMs = nowMs
                });
                return discarded;
            }
        }

        /// <summary>
        /// 真实相机帧进入处理时立即认领队首编码（无论后续检测队列是否接受）。
        ///   认领即出队：帧随后因背压/限速/转换失败被丢弃时，编码也已经随该帧核销，
        ///   不会留给下一帧；连续运行普通帧（triggered=false）不认领。
        /// </summary>
        public bool ClaimFrame(bool triggered, int nowMs, out string code)
        {
            code = null;
            if (!triggered)
                return false;
            lock (_sync)
            {
                PurgeExpiredLocked(nowMs);
                if (_pending.Count == 0)
                    return false;
                code = _pending.Dequeue().Code;
                return true;
            }
        }

        /// <summary>软触发失败时撤销刚入队的匹配编码（从最新一项向前找）。</summary>
        public bool CancelLatestMatching(string code)
        {
            lock (_sync)
            {
                PendingCode[] items = _pending.ToArray();
                int removeAt = -1;
                for (int i = items.Length - 1; i >= 0; i--)
                {
                    if (string.Equals(items[i].Code, code ?? "", StringComparison.Ordinal))
                    {
                        removeAt = i;
                        break;
                    }
                }
                if (removeAt < 0)
                    return false;

                _pending.Clear();
                for (int i = 0; i < items.Length; i++)
                {
                    if (i != removeAt)
                        _pending.Enqueue(items[i]);
                }
                return true;
            }
        }

        public int PurgeExpired(int nowMs)
        {
            lock (_sync) return PurgeExpiredLocked(nowMs);
        }

        public void Clear()
        {
            lock (_sync) _pending.Clear();
        }

        private int PurgeExpiredLocked(int nowMs)
        {
            int removed = 0;
            while (_pending.Count > 0)
            {
                PendingCode first = _pending.Peek();
                int age = unchecked(nowMs - first.EnqueuedMs);
                if (age < _timeoutMs)
                    break;
                _pending.Dequeue();
                removed++;
            }
            return removed;
        }
    }
}
