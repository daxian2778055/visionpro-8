using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:定制存图（铭泰定子/转子）单相机配置。
    ///   Folder = 根目录下的一级目录，可留空（不留这一层）；多台相机填同一个名字即合并到同一目录
    ///            （例：相机1=顶部、相机4=底部，都填"啊啊啊"→ 同型号产品的图落进同一个文件夹）
    ///   Name   = 存图名称（不含扩展名），支持 {相机} {序号} {日期} {时间} {文件夹}
    ///   Slots  = 每个产品该相机拍几张（定子内壁/外壁 3，顶部/底部 1，转子 1）
    /// 说明：文件名固定 + 槽位循环，同一文件夹拍第 N+1 次时覆盖第 1 张，正是现场要求的
    ///   "拍多了自动覆盖、稳定满 8 张"。
    /// </summary>
    public sealed class CameraSaveSetting
    {
        public bool Enabled;
        public string Folder;
        public string Name;
        public int Slots;
        // ch:v1.3.70 产品编号来源：0=跟随触发值（兼容旧行为：字符串触发用触发串，其余用 vpp triggerZifu）；
        //   1=ModbusTCP / 2=ModbusRTU / 3=Fins，Channel 为对应通讯页的通道键。
        //   触发拍照存图时取该通道最近一次成功读取的实时值作为产品编码（存图目录名）。
        public int ProductCodeProtocol;
        public string ProductCodeChannel;

        public CameraSaveSetting()
        {
            Enabled = false;
            Folder = "";
            Name = "";
            Slots = 1;
            ProductCodeProtocol = CommChannelInfo.ProtocolFollowTrigger;
            ProductCodeChannel = "";
        }

        /// <summary>ch:v1.3.70 是否配置了独立的通讯通道作为产品编号来源。</summary>
        public bool HasProductCodeSource
        {
            get
            {
                return CommChannelInfo.IsValidProtocol(ProductCodeProtocol)
                    && !string.IsNullOrEmpty((ProductCodeChannel ?? "").Trim());
            }
        }

        public CameraSaveSetting Clone()
        {
            CameraSaveSetting c = new CameraSaveSetting();
            c.Enabled = Enabled;
            c.Folder = Folder ?? "";
            c.Name = Name ?? "";
            c.Slots = Slots;
            c.ProductCodeProtocol = ProductCodeProtocol;
            c.ProductCodeChannel = ProductCodeChannel ?? "";
            return c;
        }
    }

    /// <summary>
    /// ch:定制存图总配置（存 code.ini [saveimage] 段）。
    /// </summary>
    public sealed class SaveImageSettings
    {
        public const int CameraCount = 8;
        public const string DefaultRoot = @"E:\fuNok";
        public const string DefaultDateFormat = "yyyy-MM-dd";
        public const int MinJpegQuality = 50;
        public const int MaxJpegQuality = 100;
        public const int MaxSlots = 20;
        public const int MaxRetentionDays = 3650;
        /// <summary>ch:单段目录名/文件名最大长度（与 SanitizeSegment 截断保持一致）。</summary>
        public const int MaxSegmentLength = 80;

        public bool Enabled;
        public string Root;
        public string DateFormat;
        public bool Jpeg;
        public int JpegQuality;
        /// <summary>ch:保留天数，0=不自动删除；启动时清理更早的“日期”文件夹。</summary>
        public int RetentionDays;
        public readonly CameraSaveSetting[] Cameras;

        public SaveImageSettings()
        {
            Enabled = false;
            Root = DefaultRoot;
            DateFormat = DefaultDateFormat;
            Jpeg = false;
            JpegQuality = 90;
            RetentionDays = 30;
            Cameras = new CameraSaveSetting[CameraCount];
            for (int i = 0; i < CameraCount; i++)
                Cameras[i] = new CameraSaveSetting();
        }

        public SaveImageSettings Clone()
        {
            SaveImageSettings s = new SaveImageSettings();
            s.Enabled = Enabled;
            s.Root = Root;
            s.DateFormat = DateFormat;
            s.Jpeg = Jpeg;
            s.JpegQuality = JpegQuality;
            s.RetentionDays = RetentionDays;
            for (int i = 0; i < CameraCount; i++)
                s.Cameras[i] = Cameras[i] == null ? new CameraSaveSetting() : Cameras[i].Clone();
            return s;
        }
    }

    /// <summary>
    /// ch:定制存图的 ini 读写与路径/文件名规则（纯托管，单测直链）。
    /// </summary>
    public static class SaveImageSettingsStore
    {
        private const string InvalidSegmentChars = "\\/:*?\"<>|";

        public static SaveImageSettings Load(Func<string, string, string> read)
        {
            SaveImageSettings s = new SaveImageSettings();
            if (read == null) return s;

            s.Enabled = ToBool(Clean(read("enabled", "0")));

            // ch:现场常从资源管理器地址栏复制带引号的路径，路径里不允许引号，去掉首尾引号更稳妥
            string root = Clean(read("root", SaveImageSettings.DefaultRoot)).Trim('"');
            if (root.Length > 0) s.Root = root;

            string dateFormat = Clean(read("dateformat", SaveImageSettings.DefaultDateFormat));
            if (dateFormat.Length > 0) s.DateFormat = dateFormat;

            string format = Clean(read("format", "bmp")).ToLowerInvariant();
            s.Jpeg = format == "jpg" || format == "jpeg";
            s.JpegQuality = ClampInt(Clean(read("quality", "90")),
                SaveImageSettings.MinJpegQuality, SaveImageSettings.MaxJpegQuality, 90);
            s.RetentionDays = ClampInt(Clean(read("keepdays", "30")),
                0, SaveImageSettings.MaxRetentionDays, 30);

            for (int i = 0; i < SaveImageSettings.CameraCount; i++)
            {
                string prefix = "cam" + (i + 1).ToString(CultureInfo.InvariantCulture);
                CameraSaveSetting c = s.Cameras[i];
                c.Enabled = ToBool(Clean(read(prefix + "_enabled", "0")));
                c.Folder = Clean(read(prefix + "_dir", ""));
                c.Name = Clean(read(prefix + "_name", ""));
                c.Slots = ClampInt(Clean(read(prefix + "_slots", "1")), 1, SaveImageSettings.MaxSlots, 1);

                // ch:v1.3.70 产品编号来源：旧配置文件没有这两个键 → 默认跟随触发值，保持原行为；
                //   非法协议号/空通道按跟随触发值处理，不把 99 之类的手改值钳成某个协议造成误取通道
                int codeProto;
                if (!int.TryParse(Clean(read(prefix + "_code_proto", "0")),
                    NumberStyles.Integer, CultureInfo.InvariantCulture, out codeProto)
                    || !CommChannelInfo.IsValidProtocol(codeProto))
                    codeProto = CommChannelInfo.ProtocolFollowTrigger;
                string codeChannel = Clean(read(prefix + "_code_ch", ""));
                if (!CommChannelInfo.IsValidProtocol(codeProto) || codeChannel.Length == 0)
                {
                    codeProto = CommChannelInfo.ProtocolFollowTrigger;
                    codeChannel = "";
                }
                c.ProductCodeProtocol = codeProto;
                c.ProductCodeChannel = codeChannel;
            }
            return s;
        }

        public static void Save(SaveImageSettings s, Action<string, string> write)
        {
            if (s == null || write == null) return;
            write("enabled", s.Enabled ? "1" : "0");
            write("root", s.Root ?? "");
            write("dateformat", string.IsNullOrEmpty(s.DateFormat) ? SaveImageSettings.DefaultDateFormat : s.DateFormat);
            write("format", s.Jpeg ? "jpg" : "bmp");
            write("quality", s.JpegQuality.ToString(CultureInfo.InvariantCulture));
            write("keepdays", Math.Max(0, Math.Min(SaveImageSettings.MaxRetentionDays, s.RetentionDays))
                .ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < SaveImageSettings.CameraCount; i++)
            {
                string prefix = "cam" + (i + 1).ToString(CultureInfo.InvariantCulture);
                CameraSaveSetting c = s.Cameras != null && i < s.Cameras.Length && s.Cameras[i] != null
                    ? s.Cameras[i]
                    : new CameraSaveSetting();
                write(prefix + "_enabled", c.Enabled ? "1" : "0");
                write(prefix + "_dir", c.Folder ?? "");
                write(prefix + "_name", c.Name ?? "");
                write(prefix + "_slots", Math.Max(1, Math.Min(SaveImageSettings.MaxSlots, c.Slots)).ToString(CultureInfo.InvariantCulture));
                write(prefix + "_code_proto", c.HasProductCodeSource
                    ? c.ProductCodeProtocol.ToString(CultureInfo.InvariantCulture)
                    : CommChannelInfo.ProtocolFollowTrigger.ToString(CultureInfo.InvariantCulture));
                write(prefix + "_code_ch", c.HasProductCodeSource ? (c.ProductCodeChannel ?? "").Trim() : "");
            }
        }

        /// <summary>
        /// ch:v1.3.64 P2-5 保存失败时按调用方提供的旧值回滚已写键，避免 INI 留下半套新配置。
        ///   oldValues 为 null 的键视为原先不存在；回滚本身失败只记录并继续尝试其余键，最终抛出原异常。
        /// </summary>
        public static void SaveWithRollback(SaveImageSettings s, Action<string, string> write,
            Func<string, string> readOldValue, Action<string> rollbackLog)
        {
            if (s == null || write == null) return;
            var written = new List<string>();
            // ch:v1.3.66 P2-1 旧值必须在“首次写该键之前”抓取。原实现失败回滚时才调用
            //   readOldValue，而调用方传的是实时 INI 读取，读到的已是刚写入的新值 → 回滚无效。
            var oldValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Save(s, delegate (string key, string val)
                {
                    if (!oldValues.ContainsKey(key))
                        oldValues[key] = readOldValue == null ? null : readOldValue(key);
                    // ch:先登记再写：即使 write 内部已落盘但返回失败/抛异常，也会尝试回滚当前键
                    written.Add(key);
                    write(key, val);
                });
            }
            catch (Exception ex)
            {
                for (int i = written.Count - 1; i >= 0; i--)
                {
                    string key = written[i];
                    try
                    {
                        string oldVal;
                        if (!oldValues.TryGetValue(key, out oldVal))
                            oldVal = null;
                        write(key, oldVal ?? "");
                    }
                    catch (Exception rbEx)
                    {
                        if (rollbackLog != null)
                            rollbackLog("回滚 saveimage 键失败 " + key + ":" + rbEx.Message);
                    }
                }
                if (rollbackLog != null)
                    rollbackLog("存图设置保存失败，已尝试回滚 " + written.Count + " 个已写键:" + ex.Message);
                throw;
            }
        }

        /// <summary>
        /// ch:拼 根目录\相机目录\日期\触发字符串。相机目录为空则不留这一层。
        /// 根目录为空返回空串（调用方跳过存图并记日志）；日期格式非法时回退 yyyy-MM-dd。
        /// </summary>
        public static string BuildFolderPath(string root, string dateFormat, string folderName, DateTime now,
            string cameraFolder = null)
        {
            string r = (root ?? "").Trim();
            if (r.Length == 0) return "";

            string fmt = (dateFormat ?? "").Trim();
            if (fmt.Length == 0) fmt = SaveImageSettings.DefaultDateFormat;

            string dateText;
            try
            {
                dateText = now.ToString(fmt, CultureInfo.InvariantCulture);
            }
            catch (FormatException)
            {
                dateText = now.ToString(SaveImageSettings.DefaultDateFormat, CultureInfo.InvariantCulture);
            }
            if (string.IsNullOrEmpty(dateText))
                dateText = now.ToString(SaveImageSettings.DefaultDateFormat, CultureInfo.InvariantCulture);

            string dateSeg = SanitizeSegment(dateText);
            if (dateSeg.Length == 0)
                dateSeg = now.ToString(SaveImageSettings.DefaultDateFormat, CultureInfo.InvariantCulture);

            string product = SanitizeProductFolder(folderName);
            if (product.Length == 0) product = "未命名产品";

            string camDir = SanitizeSegment(cameraFolder);
            if (camDir.Length > 0)
                return Path.Combine(r, camDir, dateSeg, product);
            return Path.Combine(r, dateSeg, product);
        }

        /// <summary>
        /// ch:按存图名称渲染文件名（不含扩展名）。名称为空时用"相机N"兜底；
        /// Slots 大于 1 且名称没写 {序号} 时自动追加 _序号，
        /// 保证"同一相机同一文件夹拍 3 张"得到 3 个不同文件，而不是互相覆盖只剩 1 张。
        /// </summary>
        public static string RenderFileName(CameraSaveSetting cam, int camIndex, string folderName, DateTime now, int slot)
        {
            if (slot < 1) slot = 1;
            int slots = cam != null ? Math.Max(1, cam.Slots) : 1;

            string name = cam != null ? (cam.Name ?? "").Trim() : "";
            if (name.Length == 0)
                name = "相机" + camIndex.ToString(CultureInfo.InvariantCulture);

            bool hasSlotToken = name.IndexOf("{序号}", StringComparison.Ordinal) >= 0
                || name.IndexOf("{slot}", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("{num}", StringComparison.OrdinalIgnoreCase) >= 0;

            string rendered = ApplyTemplate(name, camIndex, slot, now, folderName);
            if (slots > 1 && !hasSlotToken)
            {
                // ch:先给 "_序号" 留位置再截断——原实现先拼后缀再统一截到 80 字符，
                //   名称接近 80 字符时后缀被截掉，同一相机 3 个槽位又变成同一个文件名互相覆盖。
                string suffix = "_" + slot.ToString(CultureInfo.InvariantCulture);
                string baseName = SanitizeSegment(rendered);
                if (baseName.Length == 0)
                    baseName = "相机" + camIndex.ToString(CultureInfo.InvariantCulture);
                int keep = SaveImageSettings.MaxSegmentLength - suffix.Length;
                if (keep < 1) keep = 1;
                if (baseName.Length > keep)
                    baseName = baseName.Substring(0, keep).Trim().TrimEnd('.');
                rendered = baseName + suffix;
            }
            rendered = SanitizeSegment(rendered);
            if (rendered.Length == 0)
                rendered = "相机" + camIndex.ToString(CultureInfo.InvariantCulture) + "_" + slot.ToString(CultureInfo.InvariantCulture);
            return rendered;
        }

        /// <summary>ch:列出某相机 1..Slots 各槽位会写出的全部文件名（不含扩展名），供热路径冲突检测。</summary>
        public static string[] RenderFileNamesForSlots(CameraSaveSetting cam, int camIndex, string folderName, DateTime now)
        {
            int slots = cam != null ? Math.Max(1, cam.Slots) : 1;
            string[] names = new string[slots];
            for (int i = 0; i < slots; i++)
                names[i] = RenderFileName(cam, camIndex, folderName, now, i + 1);
            return names;
        }

        /// <summary>
        /// ch:保存前冲突检测：两台启用的相机在同一个相机目录下写出同一个文件名，就会互相覆盖。
        ///   比较的是 SanitizeSegment 之后的目录 + 各槽位实际文件名，所以
        ///   "A/B" 与 "A_B"、超长名截断、"_2" 撞上别的相机的第 2 槽位都能拦住。
        ///   返回 null 表示无冲突，否则返回可直接显示给用户的说明。
        /// </summary>
        public static string FindOutputConflict(SaveImageSettings settings, DateTime now)
        {
            if (settings == null || settings.Cameras == null) return null;

            HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < SaveImageSettings.CameraCount && i < settings.Cameras.Length; i++)
            {
                CameraSaveSetting cam = settings.Cameras[i];
                if (cam == null || !cam.Enabled) continue;

                string folderKey = SanitizeSegment(cam.Folder);
                string[] names = RenderFileNamesForSlots(cam, i + 1, "触发字符串", now);
                for (int k = 0; k < names.Length; k++)
                {
                    if (used.Add(folderKey + "|" + names[k])) continue;

                    return "相机" + (i + 1).ToString(CultureInfo.InvariantCulture)
                        + " 与前面某台相机会写出同一个文件："
                        + (folderKey.Length == 0 ? "" : folderKey + "\\") + names[k]
                        + "\r\n两台相机会互相覆盖，请改掉其中一台的存图目录或存图名称。"
                        + "\r\n（\\ / : * ? \" < > | 等非法字符存图时会替换成 _）";
                }
            }
            return null;
        }

        private static string ApplyTemplate(string template, int camIndex, int slot, DateTime now, string folderName)
        {
            string s = template ?? "";
            // ch:大小写都要替换——原实现用区分大小写的 Replace，而 hasSlotToken 用不区分大小写判断，
            //   写成 {SLOT}/{NUM} 时不会被替换、也不会补 _序号，N 张图全落到同一个文件。
            s = ReplaceTokenIgnoreCase(s, "{相机}", camIndex.ToString(CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{cam}", camIndex.ToString(CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{序号}", slot.ToString(CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{slot}", slot.ToString(CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{num}", slot.ToString(CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{日期}", now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{date}", now.ToString("yyyyMMdd", CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{时间}", now.ToString("HHmmss", CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{time}", now.ToString("HHmmss", CultureInfo.InvariantCulture));
            s = ReplaceTokenIgnoreCase(s, "{文件夹}", folderName ?? "");
            s = ReplaceTokenIgnoreCase(s, "{folder}", folderName ?? "");
            return s;
        }

        private static string ReplaceTokenIgnoreCase(string text, string token, string value)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(token)) return text ?? "";
            value = value ?? "";

            int idx = text.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return text;

            StringBuilder sb = new StringBuilder(text.Length + value.Length);
            int pos = 0;
            while (idx >= 0)
            {
                sb.Append(text, pos, idx - pos);
                sb.Append(value);
                pos = idx + token.Length;
                idx = text.IndexOf(token, pos, StringComparison.OrdinalIgnoreCase);
            }
            sb.Append(text, pos, text.Length - pos);
            return sb.ToString();
        }

        /// <summary>ch:把一段文本变成合法的 Windows 文件名/目录名（非法字符与控制字符替换为 _）。</summary>
        public static string SanitizeSegment(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                bool bad = c < 32 || InvalidSegmentChars.IndexOf(c) >= 0;
                sb.Append(bad ? '_' : c);
            }
            string r = sb.ToString().Trim().TrimEnd('.');
            if (r == "." || r == "..") return "";
            // ch:v1.3.64 P2-4 Windows 保留设备名（含 CON.jpg 这类“保留名+扩展名”）：
            //   不处理会导致目录创建/文件打开持续失败。统一加 "_" 前缀。
            string stem = r;
            int dot = stem.IndexOf('.');
            if (dot >= 0) stem = stem.Substring(0, dot);
            if (IsWindowsReservedName(stem))
                r = "_" + r;
            if (r.Length > SaveImageSettings.MaxSegmentLength)
                r = r.Substring(0, SaveImageSettings.MaxSegmentLength).Trim().TrimEnd('.');
            return r;
        }

        /// <summary>
        /// ch:v1.3.64 P2-3 产品编码目录专用：非法字符替换/超长截断/保留名处理后追加原始编码短哈希，
        ///   避免 A/B 与 A_B、前 72 字符相同的长编码进入同一目录。
        ///   不能把哈希放进通用 SanitizeSegment——日期格式 yyyy/MM/dd 的清洗结果还要供清理端反解。
        /// </summary>
        public static string SanitizeProductFolder(string text)
        {
            string original = (text ?? "").Trim();
            string safe = SanitizeSegment(original);
            if (safe.Length == 0) return "";
            bool changed = !string.Equals(original, safe, StringComparison.Ordinal)
                || original.Length > SaveImageSettings.MaxSegmentLength;
            if (!changed) return safe;

            string hash = StableNameHash(original);
            int keep = SaveImageSettings.MaxSegmentLength - hash.Length - 1;
            if (keep < 1) keep = 1;
            if (safe.Length > keep) safe = safe.Substring(0, keep).Trim().TrimEnd('.');
            return (safe.Length == 0 ? "编码" : safe) + "_" + hash;
        }

        // FNV-1a 32 位：仅用于目录名消歧，不承担安全用途；8 位十六进制足够降低现场碰撞概率。
        private static string StableNameHash(string text)
        {
            unchecked
            {
                uint hash = 2166136261;
                for (int i = 0; i < text.Length; i++)
                {
                    hash ^= text[i];
                    hash *= 16777619;
                }
                return hash.ToString("X8", CultureInfo.InvariantCulture);
            }
        }

        private static bool IsWindowsReservedName(string stem)
        {
            if (stem.Length == 0) return false;
            string upper = stem.ToUpperInvariant();
            if (upper == "CON" || upper == "PRN" || upper == "AUX" || upper == "NUL") return true;
            if (upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal)))
            {
                char n = upper[3];
                return n >= '1' && n <= '9';
            }
            return false;
        }

        private static string Clean(string s)
        {
            return (s ?? "").Replace("\0", "").Trim();
        }

        private static bool ToBool(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            return s == "1"
                || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase)
                || string.Equals(s, "on", StringComparison.OrdinalIgnoreCase);
        }

        private static int ClampInt(string s, int min, int max, int fallback)
        {
            int v;
            if (!int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v))
                return fallback;
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    /// <summary>
    /// ch:定制存图的槽位计数器：按 (文件夹 + 相机) 各自从 1 数到 Slots 再回到 1。
    ///   同一产品文件夹内同一相机重复拍照时循环覆盖，不产生无限增长的文件名；
    ///   产品文件夹变了就是新的一组槽位。线程安全，供每相机检测线程并发调用。
    /// </summary>
    public sealed class SaveSlotCounter
    {
        private sealed class Entry
        {
            public readonly object Sync = new object();
            public int Cursor;
            public DateTime LastTouched;
            // ch:v1.3.66 P2-3 恢复探测在条目自己的锁内执行，不持有全局 entries 锁。
            public int RestoreState; // 0=未探测 2=完成
        }

        private const int PruneThreshold = 4096;
        private readonly Dictionary<string, Entry> _entries =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

        public int GetNextSlot(string folder, int camIndex, int slots, DateTime now, Func<int, bool> slotExists = null)
        {
            if (slots < 1) slots = 1;
            string key = (folder ?? "") + "|" + camIndex.ToString(CultureInfo.InvariantCulture);
            Entry e;
            lock (_entries)
            {
                if (!_entries.TryGetValue(key, out e))
                {
                    e = new Entry();
                    _entries[key] = e;
                }
                e.LastTouched = now;
                if (_entries.Count > PruneThreshold)
                    Prune(now);
            }

            // ch:v1.3.66 P2-3 同目录+相机串行恢复/取号；慢盘探测只阻塞这一产品目录，
            //   不再持有全局 _entries 锁，其他相机/产品目录可继续取槽位。
            lock (e.Sync)
            {
                if (slotExists != null && e.RestoreState == 0)
                {
                    e.Cursor = DetectRestoredCursor(slots, slotExists);
                    e.RestoreState = 2;
                }
                int slot = (e.Cursor % slots) + 1;
                e.Cursor = (e.Cursor + 1) % slots;
                e.LastTouched = now;
                return slot;
            }
        }

        // ch:v1.3.64 P2-1 软件重启后计数从 1 开始会覆盖未拍满产品的第 1 张。
        //   首次遇到该目录时探测 1..Slots：从第一个缺失槽位继续；全部存在则回到 1（循环覆盖语义）。
        private static int DetectRestoredCursor(int slots, Func<int, bool> slotExists)
        {
            if (slotExists == null) return 0;
            try
            {
                bool any = false;
                for (int s = 1; s <= slots; s++)
                {
                    if (slotExists(s)) { any = true; continue; }
                    return s - 1;
                }
                return any ? 0 : 0;
            }
            catch
            {
                return 0; // 探测失败不阻断存图，按原行为从 1 开始
            }
        }

        public int Count
        {
            get { lock (_entries) return _entries.Count; }
        }

        public void Reset()
        {
            lock (_entries) _entries.Clear();
        }

        private void Prune(DateTime now)
        {
            List<string> stale = new List<string>();
            foreach (KeyValuePair<string, Entry> kv in _entries)
            {
                if ((now - kv.Value.LastTouched).TotalHours >= 6)
                    stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++)
                _entries.Remove(stale[i]);
            // ch:v1.3.64 P2-2 不再 Clear() 全部活动项：超过上限说明产品目录很多，
            //   整体清空会让仍在生产的目录槽位回到 1 并覆盖旧图。改为淘汰最旧的若干项。
            while (_entries.Count > PruneThreshold)
            {
                string oldestKey = null;
                DateTime oldest = DateTime.MaxValue;
                foreach (KeyValuePair<string, Entry> kv in _entries)
                {
                    if (kv.Value.LastTouched < oldest)
                    {
                        oldest = kv.Value.LastTouched;
                        oldestKey = kv.Key;
                    }
                }
                if (oldestKey == null) break;
                _entries.Remove(oldestKey);
            }
        }
    }
}
