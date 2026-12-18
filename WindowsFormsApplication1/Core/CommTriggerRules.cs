using System;
using System.Globalization;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.71 通讯触发“返回值回写”判定结果。
    /// </summary>
    public enum TriggerFeedbackAction
    {
        /// <summary>不派发触发事件、不回写返回值。</summary>
        None,
        /// <summary>先派发触发事件，派发成功后把“返回值”回写到触发通道。</summary>
        DispatchThenAck,
        /// <summary>本轮触发已派发过，只重试回写“返回值”（上一轮回写失败）。</summary>
        AckOnly
    }

    /// <summary>
    /// ch:v1.3.71 通讯触发“返回值回写 + 锁存”纯逻辑（ModbusTCP / ModbusRTU / Fins 共用）。
    ///   历史实现把 camera_dic[cam][1]（界面“返回值”）当作“上次读到的值”，触发后把它改成读到的值，
    ///   且从不把返回值写回触发寄存器：PLC 写 1 后寄存器一直是 1，本机把 1 当已处理值后不再触发，
    ///   现场表现就是“触发寄存器为 1 却不再拍照、也不归零”。
    ///   本规则把 [1] 还原为“返回值/复位值”：读到非返回值时回写返回值（如 0）形成闭环，
    ///   并用锁存保证一次触发只派发一次；回写失败时下轮继续重试回写但不重复派发。
    /// </summary>
    public sealed class CommTriggerFeedbackState
    {
        public const int MinCamera = 1;
        public const int MaxCamera = 10;

        private readonly bool[] _latched = new bool[MaxCamera + 1];

        /// <summary>ch:清除全部相机锁存（重连/清空配置/重新加载时调用）。</summary>
        public void ResetAll()
        {
            Array.Clear(_latched, 0, _latched.Length);
        }

        /// <summary>ch:复位指定相机锁存；相机号越界时忽略。</summary>
        public void Reset(int camera)
        {
            if (camera >= MinCamera && camera <= MaxCamera)
                _latched[camera] = false;
        }

        public bool IsLatched(int camera)
        {
            return camera >= MinCamera && camera <= MaxCamera && _latched[camera];
        }

        public void MarkDispatched(int camera)
        {
            if (camera >= MinCamera && camera <= MaxCamera)
                _latched[camera] = true;
        }

        /// <summary>ch:通道值规范化：去 NUL、去首尾空白；null 视为空串。</summary>
        public static string Normalize(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return value.Replace("\0", "").Trim();
        }

        /// <summary>
        /// ch:界面“返回值”是否为该通道格式可回写的有效值。
        ///   仅处理 int/long/float 触发；string 触发仍走 ClearStringTrigger 清零逻辑，不在此判定。
        /// </summary>
        public static bool IsValidReturnValue(string format, string returnValue)
        {
            string fmt = (format ?? "").Trim().ToLowerInvariant();
            string text = Normalize(returnValue);
            if (text.Length == 0) return false;
            if (fmt == "int")
            {
                short v;
                return short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
            }
            if (fmt == "long")
            {
                int v;
                return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
            }
            if (fmt == "float")
            {
                float v;
                return float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            }
            return false;
        }

        /// <summary>
        /// ch:决定本次轮询的动作：
        ///   - 未使能 / 返回值无效 / 当前值等于返回值 → None（调用方需复位锁存）；
        ///   - 未运行（未 armed）→ None（保持寄存器原值，不消费触发）；
        ///   - 已锁存（上次已派发）→ AckOnly（只重试回写返回值）；
        ///   - 否则 → DispatchThenAck。
        /// </summary>
        public static TriggerFeedbackAction Decide(bool armed, bool feedbackEnabled, bool returnValueValid,
            bool valueEqualsReturn, bool latched)
        {
            if (!feedbackEnabled || !returnValueValid || valueEqualsReturn)
                return TriggerFeedbackAction.None;
            if (!armed)
                return TriggerFeedbackAction.None;
            return latched ? TriggerFeedbackAction.AckOnly : TriggerFeedbackAction.DispatchThenAck;
        }
    }
}
