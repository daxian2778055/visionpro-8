using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Cognex.VisionPro;
using Cognex.VisionPro.PMAlign;
using Cognex.VisionPro.ToolBlock;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.69 模板问题只读取证：生成工具块内 PMAlign 工具/训练图/训练区域/搜索区域的稳定指纹。
    /// 目的：区分“内存中的工具对象或 ROI 几何值发生变化”与“原生编辑器仅把运行图像/坐标空间显示错位”。
    /// 约束：
    ///   ① 只读属性，不调用 Train/Run/CreateLastRunRecord，不修改 SearchRegion.SelectedSpaceName；
    ///   ② 单个工具/图像读取失败只记录 unavailable，不影响打开方案窗口；
    ///   ③ 训练图通过 ToBitmap 取副本后按网格抽样哈希，不直接访问/释放 VisionPro 像素内存；
    ///   ④ 调用方必须在 blockLock 内调用（或接受内部 TryEnter 保护），避免与检测线程 Run 并发读工具对象。
    /// </summary>
    internal static class TemplateDiagnostics
    {
        private const int MaxDepth = 5;
        private const int MaxTools = 400;
        private const int MaxImages = 30;
        private const int MaxPatterns = 80;

        // ch:v1.3.69 跨重启基线：key=相机号 + 工具完整路径（不含对象哈希），value=该工具的稳定指纹行。
        //   只保存诊断文本，不保存/反序列化任何 VisionPro 对象；文件位于 Log\TemplateFingerprints，便于随日志一起取回。
        private static readonly object BaselineSync = new object();
        private static readonly Dictionary<string, string> LastSnapshot = new Dictionary<string, string>(StringComparer.Ordinal);
        private static string _baselineDir;
        private static string _snapshotDir;
        private static int _snapshotCount;

        /// <summary>
        /// 逐工具采集并与“本次进程上次快照 + 上次程序落盘基线”比较，只输出发生变化的工具。
        /// 返回摘要（工具数/变化数/基线文件），完整当前快照仅在首次或需要时写基线文件。
        /// </summary>
        public static string CompareAndSaveBaseline(int cameraNo, CogToolBlock block, string stage)
        {
            return CompareAndSaveBaseline(cameraNo, block, stage, true, true, null);
        }

        public static string CompareAndSaveBaseline(int cameraNo, CogToolBlock block, string stage,
            bool hashImages, bool updateBaseline)
        {
            return CompareAndSaveBaseline(cameraNo, block, stage, hashImages, updateBaseline, null);
        }

        /// <param name="hashImages">关闭后轻量复查传 false，只记录训练图尺寸/空间，不 ToBitmap/哈希。</param>
        /// <param name="updateBaseline">关闭后复查传 false，只比较不写基线、不刷新内存快照。</param>
        /// <param name="blockLock">与检测 Run 互斥的锁对象；仅在结构采集阶段短暂持有，训练图哈希在锁外执行。</param>
        public static string CompareAndSaveBaseline(int cameraNo, CogToolBlock block, string stage,
            bool hashImages, bool updateBaseline, object blockLock)
        {
            try
            {
                if (block == null)
                    return "block=null";

                List<ToolFingerprint> tools;
                List<ICogImage> pendingImages = null;
                bool lockTaken = false;
                if (blockLock != null)
                {
                    // ch:v1.3.69 后台最多等300ms；拿不到锁只跳过本次快照，不阻塞 UI/检测
                    System.Threading.Monitor.TryEnter(blockLock, 300, ref lockTaken);
                    if (!lockTaken)
                        return "工具数=0 阶段=" + stage + " 跳过：等待 blockLock 超时";
                }
                try
                {
                    // ch:v1.3.69 锁内只做结构/区域读取；训练图 ToBitmap+哈希延后到锁外，避免长时间占用 blockLock 阻塞检测
                    tools = CollectTools(block, hashImages, hashImages, out pendingImages);
                }
                finally
                {
                    if (lockTaken) System.Threading.Monitor.Exit(blockLock);
                }
                ResolveDeferredImageHashes(tools, pendingImages);

                int changed = 0;
                int added = 0;
                int removed = 0;
                StringBuilder diff = new StringBuilder(4096);
                string file = null;
                bool firstForCamera = false;

                lock (BaselineSync)
                {
                    firstForCamera = !HasCameraSnapshot(cameraNo);

                    if (updateBaseline)
                    {
                        try
                        {
                            EnsureBaselineDir();
                        }
                        catch (Exception exDir)
                        {
                            // ch:v1.3.69 诊断目录不可写只降级为摘要，绝不能阻断配置窗口
                            return "工具数=" + tools.Count + " 阶段=" + stage + " 基线目录不可用: " + exDir.Message;
                        }
                    }
                    file = _baselineDir != null ? Path.Combine(_baselineDir, "cam" + cameraNo + ".baseline.txt") : "";
                    Dictionary<string, string> disk = LoadBaseline(file);
                    HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);

                    foreach (ToolFingerprint tool in tools)
                    {
                        seen.Add(tool.Key);
                        string sessionKey = cameraNo + "|" + tool.Key;
                        string previous;
                        if (LastSnapshot.TryGetValue(sessionKey, out previous))
                        {
                            // ch:v1.3.69 关闭后无哈希快照与打开前哈希快照比较时，去掉训练图哈希字段避免误报
                            if (!string.Equals(NormalizeBaseline(previous, false, !hashImages),
                                NormalizeBaseline(tool.Fingerprint, false, !hashImages), StringComparison.Ordinal))
                            {
                                changed++;
                                AppendDiff(diff, "本次进程内变化", tool.Key, previous, tool.Fingerprint);
                            }
                        }
                        else if (disk.Count > 0)
                        {
                            if (!disk.TryGetValue(tool.Key, out previous))
                            {
                                added++;
                                diff.AppendLine("【模板差异】新增工具 ").Append(tool.Key);
                            }
                            else if (!string.Equals(NormalizeBaseline(previous, true, !hashImages),
                                NormalizeBaseline(tool.Fingerprint, true, !hashImages), StringComparison.Ordinal))
                            {
                                changed++;
                                AppendDiff(diff, "与上次程序基线不同", tool.Key, previous, tool.Fingerprint);
                            }
                        }
                        if (updateBaseline)
                            LastSnapshot[sessionKey] = tool.Fingerprint;
                    }

                    foreach (KeyValuePair<string, string> kv in disk)
                    {
                        if (!seen.Contains(kv.Key))
                        {
                            removed++;
                            diff.AppendLine("【模板差异】基线中的工具本次不存在: ").Append(kv.Key);
                        }
                    }

                    if (updateBaseline)
                    {
                        // ch:每次打开都刷新为最新基线；异常现场请同时保留上一版 .prev.txt（写入前滚动一次），
                        //   这样“正常→异常→重启后正常”三次打开可分别对照，不会被最新正常快照覆盖掉异常证据。
                        try
                        {
                            if (File.Exists(file))
                                File.Copy(file, file + ".prev.txt", true);
                            File.WriteAllText(file, BuildBaselineText(cameraNo, tools), Encoding.UTF8);
                        }
                        catch (Exception ex)
                        {
                            diff.AppendLine("【模板差异】基线写入失败: " + ex.Message);
                        }
                    }
                }

                string summary = "工具数=" + tools.Count + " 变化=" + changed + " 新增=" + added
                    + " 缺失=" + removed + " 阶段=" + stage + " 基线=\"" + file + "\"";
                if (diff.Length > 0)
                    return summary + "\r\n" + diff;
                if (firstForCamera && updateBaseline)
                {
                    // 首次或跨重启第一次打开：主日志留完整基线，便于现场不取额外文件也能看到每个工具。
                    StringBuilder full = new StringBuilder(8192);
                    foreach (ToolFingerprint tool in tools)
                        full.AppendLine().Append("【模板基线】").Append(tool.Key).AppendLine().Append(tool.Fingerprint);
                    return summary + "（本相机首次记录，以下为完整基线）" + full;
                }
                return summary + "（与上次相比无差异）";
            }
            catch (Exception ex)
            {
                // ch:v1.3.69 诊断是旁路，任何异常都必须吞掉并由调用方记日志，绝不能影响方案窗口打开
                return "【模板取证】快照异常 stage=" + stage + ":" + ex.GetType().Name + ":" + ex.Message;
            }
        }

        private static bool HasCameraSnapshot(int cameraNo)
        {
            string prefix = cameraNo + "|";
            foreach (string key in LastSnapshot.Keys)
            {
                if (key.StartsWith(prefix, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static void AppendDiff(StringBuilder sb, string kind, string key, string oldText, string newText)
        {
            sb.Append("【模板差异】").Append(kind).Append(" path=\"").Append(key).AppendLine("\"");
            sb.Append("  上次: ").AppendLine(oneLine(oldText));
            sb.Append("  本次: ").AppendLine(oneLine(newText));
        }

        private static string oneLine(string text)
        {
            return (text ?? "").Replace("\r", " ").Replace("\n", " | ");
        }

        private static string NormalizeBaseline(string text, bool stripObjectHash, bool stripImageHash)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string result = text;
            if (stripObjectHash)
                result = System.Text.RegularExpressions.Regex.Replace(result, @"object=0x[0-9A-Fa-f]+", "object=*");
            if (stripImageHash)
                result = System.Text.RegularExpressions.Regex.Replace(result,
                    @"\s(?:sampleHash=0x[0-9A-Fa-f]+|hashSkipped=[A-Za-z0-9_]+)", " hash=*");
            return result;
        }

        private static Dictionary<string, string> LoadBaseline(string file)
        {
            Dictionary<string, string> result = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                if (string.IsNullOrEmpty(file) || !File.Exists(file)) return result;
                string key = null;
                StringBuilder value = new StringBuilder();
                foreach (string raw in File.ReadAllLines(file, Encoding.UTF8))
                {
                    if (raw.StartsWith("KEY\t", StringComparison.Ordinal))
                    {
                        if (key != null) result[key] = value.ToString();
                        key = raw.Substring(4);
                        value.Length = 0;
                    }
                    else if (key != null)
                    {
                        value.AppendLine(raw);
                    }
                }
                if (key != null) result[key] = value.ToString();
            }
            catch { /* 基线损坏只当作没有历史，不影响主程序 */ }
            return result;
        }

        private static string BuildBaselineText(int cameraNo, List<ToolFingerprint> tools)
        {
            StringBuilder sb = new StringBuilder(8192);
            sb.AppendLine("# v1.3.69 模板稳定指纹 camera=" + cameraNo + " time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"));
            foreach (ToolFingerprint tool in tools)
            {
                sb.Append("KEY\t").AppendLine(tool.Key);
                sb.AppendLine(tool.Fingerprint);
            }
            return sb.ToString();
        }

        private static void EnsureBaselineDir()
        {
            if (_baselineDir != null) return;
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            _baselineDir = Path.Combine(baseDir, "Log", "TemplateFingerprints");
            Directory.CreateDirectory(_baselineDir);
        }

        /// <summary>
        /// ch:v1.3.69 保存客户实际看到的 Form6 窗口截图（只截该窗口，不截整屏）。
        ///   同一进程最多 60 张，避免反复打开/异常变化时写满磁盘；失败只返回错误文本，不影响窗口。
        /// </summary>
        public static string CaptureEditorWindow(Form form, int cameraNo, string toolPath)
        {
            if (form == null || form.IsDisposed || !form.Visible)
                return "截图跳过：窗口不可见";
            try
            {
                int seq = System.Threading.Interlocked.Increment(ref _snapshotCount);
                if (seq > 60)
                    return "截图跳过：已达到本进程60张上限";
                if (_snapshotDir == null)
                {
                    _snapshotDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Log", "TemplateFingerprints", "Screenshots");
                    Directory.CreateDirectory(_snapshotDir);
                }

                using (Bitmap bmp = new Bitmap(form.Bounds.Width, form.Bounds.Height))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        try
                        {
                            // 优先屏幕拷贝：VisionPro 显示区可能不是普通 GDI 绘制，DrawToBitmap 会黑屏。
                            g.CopyFromScreen(form.Bounds.Left, form.Bounds.Top, 0, 0, bmp.Size, CopyPixelOperation.SourceCopy);
                        }
                        catch
                        {
                            using (Bitmap clientBmp = new Bitmap(form.Width, form.Height))
                            {
                                form.DrawToBitmap(clientBmp, new Rectangle(0, 0, form.Width, form.Height));
                                using (Graphics g2 = Graphics.FromImage(bmp))
                                    g2.DrawImage(clientBmp, 0, 0);
                            }
                        }
                    }
                    string safeTool = System.Text.RegularExpressions.Regex.Replace(toolPath ?? "unknown", @"[\\/:*?""<>|\s]+", "_");
                    if (safeTool.Length > 60) safeTool = safeTool.Substring(0, 60);
                    string file = Path.Combine(_snapshotDir,
                        DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_cam" + cameraNo + "_" + safeTool + "_" + seq + ".png");
                    bmp.Save(file, ImageFormat.Png);
                    return "截图=\"" + file + "\"";
                }
            }
            catch (Exception ex)
            {
                return "截图失败=" + ex.GetType().Name + ":" + ex.Message;
            }
        }

        private sealed class ToolFingerprint
        {
            public string Key;
            public string Fingerprint;
            public ICogTool Tool;
        }

        /// <summary>客户在原生编辑器里选中某个 PMAlign 工具时，只采集这一个工具，避免遍历/序列化整棵树。</summary>
        public static string DescribeSelectedTool(CogToolBlock root, object selected, out string path)
        {
            path = null;
            try
            {
                if (root == null || selected == null)
                    return "选中工具或工具块为空";
                path = FindToolPath(root, selected, "", 0);
                if (path == null)
                    return "选中对象不在当前工具块树中（可能是编辑页内部 Pattern 对象或已切换方案）";

                DumpContext ctx = new DumpContext { HashImages = false };
                StringBuilder sb = new StringBuilder(2048);
                CogPMAlignTool single = selected as CogPMAlignTool;
                if (single != null)
                    DumpSingleTool(single, path, ctx, sb);
                else
                {
                    CogPMAlignMultiTool multi = selected as CogPMAlignMultiTool;
                    if (multi != null)
                        DumpMultiTool(multi, path, ctx, sb);
                    else
                        return "选中对象不是 PMAlign 工具 path=\"" + path + "\"";
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                // ch:v1.3.69 诊断读取失败只返回错误文本，不能影响 Form6 计时器/窗口
                return "读取选中工具异常:" + ex.GetType().Name + ":" + ex.Message;
            }
        }

        private static string FindToolPath(CogToolBlock block, object target, string parentPath, int depth)
        {
            if (block == null || target == null || depth > MaxDepth) return null;
            int count = 0;
            foreach (object item in block.Tools)
            {
                if (++count > MaxTools) return null;
                ICogTool tool = item as ICogTool;
                if (tool == null) continue;
                string name = SafeName(tool);
                string path = parentPath.Length == 0 ? name : parentPath + "." + name;
                if (ReferenceEquals(tool, target)) return path;
                CogToolBlock child = tool as CogToolBlock;
                if (child != null)
                {
                    string found = FindToolPath(child, target, path, depth + 1);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static List<ToolFingerprint> CollectTools(CogToolBlock block, bool hashImages)
        {
            List<ICogImage> ignored;
            return CollectTools(block, hashImages, false, out ignored);
        }

        private static List<ToolFingerprint> CollectTools(CogToolBlock block, bool hashImages,
            bool deferImageHashes, out List<ICogImage> pendingImages)
        {
            List<ToolFingerprint> result = new List<ToolFingerprint>();
            pendingImages = null;
            if (block == null) return result;
            DumpContext ctx = new DumpContext { HashImages = hashImages, DeferImageHashes = deferImageHashes };
            CollectToolCollection(block.Tools, "", 0, ctx, result);
            if (ctx.PendingTrainImages.Count > 0)
                pendingImages = ctx.PendingTrainImages;
            return result;
        }

        private static void ResolveDeferredImageHashes(List<ToolFingerprint> tools, List<ICogImage> pendingImages)
        {
            if (tools == null || pendingImages == null || pendingImages.Count == 0)
                return;
            for (int i = 0; i < pendingImages.Count; i++)
            {
                string token = "@@TRAINIMG_FULL_" + i + "@@";
                string replacement = ImageContentFingerprint(pendingImages[i]);
                foreach (ToolFingerprint tool in tools)
                {
                    if (tool.Fingerprint != null && tool.Fingerprint.IndexOf(token, StringComparison.Ordinal) >= 0)
                        tool.Fingerprint = tool.Fingerprint.Replace(token, replacement);
                }
            }
        }

        private static void CollectToolCollection(System.Collections.IEnumerable tools, string parentPath,
            int depth, DumpContext ctx, List<ToolFingerprint> result)
        {
            if (tools == null || depth > MaxDepth || ctx.ToolCount >= MaxTools) return;
            foreach (object item in tools)
            {
                if (ctx.ToolCount++ >= MaxTools) return;
                ICogTool tool = item as ICogTool;
                if (tool == null) continue;
                string name = SafeName(tool);
                string path = parentPath.Length == 0 ? name : parentPath + "." + name;
                try
                {
                    CogPMAlignTool single = tool as CogPMAlignTool;
                    if (single != null)
                    {
                        StringBuilder sb = new StringBuilder(2048);
                        DumpSingleTool(single, path, ctx, sb);
                        result.Add(new ToolFingerprint { Key = "PMAlign|" + path, Fingerprint = sb.ToString(), Tool = single });
                        continue;
                    }
                    CogPMAlignMultiTool multi = tool as CogPMAlignMultiTool;
                    if (multi != null)
                    {
                        StringBuilder sb = new StringBuilder(4096);
                        DumpMultiTool(multi, path, ctx, sb);
                        result.Add(new ToolFingerprint { Key = "PMAlignMulti|" + path, Fingerprint = sb.ToString(), Tool = multi });
                        continue;
                    }
                    CogToolBlock child = tool as CogToolBlock;
                    if (child != null)
                        CollectToolCollection(child.Tools, path, depth + 1, ctx, result);
                }
                catch (Exception ex)
                {
                    result.Add(new ToolFingerprint
                    {
                        Key = "ERROR|" + path,
                        Fingerprint = "读取异常=" + ex.GetType().Name + ":" + ex.Message
                    });
                }
            }
        }

        /// <summary>生成整个工具块的指纹文本；不包含方案来源/相机等外层上下文。</summary>
        public static string BuildBlockFingerprint(CogToolBlock block)
        {
            return BuildBlockFingerprint(block, true);
        }

        /// <param name="hashImages">false 时只记录训练图基本信息，用于关闭窗口后的低成本复查。</param>
        public static string BuildBlockFingerprint(CogToolBlock block, bool hashImages)
        {
            if (block == null)
                return "block=null";
            DumpContext ctx = new DumpContext { HashImages = hashImages };
            StringBuilder sb = new StringBuilder(8192);
            try
            {
                sb.Append("blockName=\"").Append(SafeName(block)).Append("\" object=0x")
                  .Append(RuntimeHelpers.GetHashCode(block).ToString("X8"));
                DumpToolCollection(block.Tools, "", 0, ctx, sb);
            }
            catch (Exception ex)
            {
                sb.AppendLine().Append("【模板指纹】遍历工具块异常: ").Append(ex.Message);
            }
            if (ctx.ToolCount >= MaxTools)
                sb.AppendLine().Append("【模板指纹】达到工具数上限 ").Append(MaxTools).Append("，后续未遍历");
            if (ctx.PatternCount >= MaxPatterns)
                sb.AppendLine().Append("【模板指纹】达到模板数上限 ").Append(MaxPatterns).Append("，后续未遍历");
            if (ctx.ImageCount >= MaxImages)
                sb.AppendLine().Append("【模板指纹】训练图哈希达到上限 ").Append(MaxImages).Append("，后续仅记录属性");
            return sb.ToString();
        }

        private sealed class DumpContext
        {
            public int ToolCount;
            public int PatternCount;
            public int ImageCount;
            public bool HashImages = true;
            public bool DeferImageHashes;
            public List<ICogImage> PendingTrainImages = new List<ICogImage>();
        }

        private static void DumpToolCollection(System.Collections.IEnumerable tools, string parentPath,
            int depth, DumpContext ctx, StringBuilder sb)
        {
            if (tools == null || depth > MaxDepth || ctx.ToolCount >= MaxTools)
                return;

            foreach (object item in tools)
            {
                if (ctx.ToolCount++ >= MaxTools)
                    return;
                ICogTool tool = item as ICogTool;
                if (tool == null)
                    continue;

                string name = SafeName(tool);
                string path = parentPath.Length == 0 ? name : parentPath + "." + name;
                try
                {
                    CogPMAlignTool single = tool as CogPMAlignTool;
                    if (single != null)
                    {
                        DumpSingleTool(single, path, ctx, sb);
                        continue;
                    }

                    CogPMAlignMultiTool multi = tool as CogPMAlignMultiTool;
                    if (multi != null)
                    {
                        DumpMultiTool(multi, path, ctx, sb);
                        continue;
                    }

                    CogToolBlock child = tool as CogToolBlock;
                    if (child != null)
                        DumpToolCollection(child.Tools, path, depth + 1, ctx, sb);
                }
                catch (Exception ex)
                {
                    sb.AppendLine().Append("【模板指纹】path=\"").Append(path)
                      .Append("\" 读取异常=").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
                }
            }
        }

        private static void DumpSingleTool(CogPMAlignTool tool, string path, DumpContext ctx, StringBuilder sb)
        {
            sb.AppendLine();
            sb.Append("【模板指纹】path=\"").Append(path).Append("\" kind=PMAlign object=0x")
              .Append(RuntimeHelpers.GetHashCode(tool).ToString("X8"))
              .Append(" hasChanged=").Append(SafeBool(delegate { return tool.HasChanged; }, false))
              .Append(" searchRegion={").Append(RegionFingerprint(tool.SearchRegion)).Append("}")
              .Append(" inputImage={").Append(ImageBasicFingerprint(tool.InputImage)).Append("}");

            CogPMAlignPattern pattern = tool.Pattern;
            if (pattern == null)
            {
                sb.Append(" pattern=null");
                return;
            }
            DumpPattern(pattern, "", ctx, sb);
        }

        private static void DumpMultiTool(CogPMAlignMultiTool tool, string path, DumpContext ctx, StringBuilder sb)
        {
            sb.AppendLine();
            sb.Append("【模板指纹】path=\"").Append(path).Append("\" kind=PMAlignMulti object=0x")
              .Append(RuntimeHelpers.GetHashCode(tool).ToString("X8"))
              .Append(" hasChanged=").Append(SafeBool(delegate { return tool.HasChanged; }, false))
              .Append(" searchRegion={").Append(RegionFingerprint(tool.SearchRegion)).Append("}")
              .Append(" inputImage={").Append(ImageBasicFingerprint(tool.InputImage)).Append("}");

            CogPMAlignMulti multi = tool.Operator;
            if (multi == null)
            {
                sb.Append(" operator=null");
                return;
            }

            int count = SafeInt(delegate { return multi.Count; }, -1);
            bool trained = SafeBool(delegate { return multi.Trained; }, false);
            int selected = SafeInt(delegate { return multi.SelectedIndex; }, -1);
            sb.Append(" operatorCount=").Append(count).Append(" trained=").Append(trained)
              .Append(" selectedIndex=").Append(selected);

            if (count < 0)
                return;

            // ch:Item 是带索引参数的属性；用反射读取，避免不同 VisionPro 小版本索引器签名差异。
            System.Reflection.PropertyInfo itemProp = typeof(CogPMAlignMulti).GetProperty("Item");
            for (int i = 0; i < count && ctx.PatternCount < MaxPatterns; i++)
            {
                try
                {
                    CogPMAlignPatternItem item = null;
                    if (itemProp != null)
                        item = itemProp.GetValue(multi, new object[] { i }) as CogPMAlignPatternItem;
                    if (item == null)
                        continue;

                    ctx.PatternCount++;
                    string itemName = SafeString(delegate { return item.Name; });
                    int uid = SafeInt(delegate { return item.UniqueID; }, -1);
                    bool changed = SafeBool(delegate { return item.ChangedSinceMultiTrain; }, false);
                    sb.AppendLine();
                    sb.Append("【模板指纹】path=\"").Append(path).Append("\" item[").Append(i)
                      .Append("] name=\"").Append(itemName).Append("\" uid=").Append(uid)
                      .Append(" changedSinceTrain=").Append(changed)
                      .Append(" hasChanged=").Append(SafeBool(delegate { return item.HasChanged; }, false));
                    DumpPattern(item.Pattern, "      ", ctx, sb);
                }
                catch (Exception ex)
                {
                    sb.AppendLine().Append("      读取 item[").Append(i).Append("] 异常=").Append(ex.Message);
                }
            }
        }

        private static void DumpPattern(CogPMAlignPattern pattern, string indent, DumpContext ctx, StringBuilder sb)
        {
            if (pattern == null)
            {
                sb.Append(" pattern=null");
                return;
            }

            bool trained = SafeBool(delegate { return pattern.Trained; }, false);
            string trainMode = SafeString(delegate { return pattern.TrainMode.ToString(); });
            string regionMode = SafeString(delegate { return pattern.TrainRegionMode.ToString(); });
            sb.AppendLine();
            sb.Append(indent).Append("pattern object=0x").Append(RuntimeHelpers.GetHashCode(pattern).ToString("X8"))
              .Append(" trained=").Append(trained)
              .Append(" trainMode=").Append(trainMode)
              .Append(" trainRegionMode=").Append(regionMode)
              .Append(" origin={").Append(TransformFingerprint(pattern.Origin)).Append("}")
              .Append(" trainRegion={").Append(RegionFingerprint(pattern.TrainRegion)).Append("}")
              .Append(" trainImage={");

            if (ctx.ImageCount < MaxImages)
            {
                ctx.ImageCount++;
                if (!ctx.HashImages)
                {
                    sb.Append(ImageBasicFingerprint(pattern.TrainImage)).Append(" hashSkipped=closeSnapshot");
                }
                else if (ctx.DeferImageHashes)
                {
                    int imageIndex = ctx.PendingTrainImages.Count;
                    ctx.PendingTrainImages.Add(pattern.TrainImage);
                    sb.Append("@@TRAINIMG_FULL_").Append(imageIndex).Append("@@");
                }
                else
                {
                    sb.Append(ImageContentFingerprint(pattern.TrainImage));
                }
            }
            else
            {
                sb.Append(ImageBasicFingerprint(pattern.TrainImage)).Append(" hashSkipped=budget");
            }
            sb.Append("}");
        }

        private static string RegionFingerprint(ICogRegion region)
        {
            if (region == null)
                return "null";
            try
            {
                string type = region.GetType().Name;
                string space = SafeString(delegate
                {
                    object v = region.GetType().GetProperty("SelectedSpaceName").GetValue(region, null);
                    return v == null ? "" : v.ToString();
                });

                CogRectangleAffine affine = region as CogRectangleAffine;
                if (affine != null)
                {
                    return type + " center=" + F(affine.CenterX) + "," + F(affine.CenterY)
                        + " rot=" + F(affine.Rotation)
                        + " sides=" + F(affine.SideXLength) + "," + F(affine.SideYLength)
                        + " space=\"" + space + "\"";
                }

                CogRectangle rect = region as CogRectangle;
                if (rect != null)
                {
                    return type + " center=" + F(rect.CenterX) + "," + F(rect.CenterY)
                        + " size=" + F(rect.Width) + "," + F(rect.Height)
                        + " space=\"" + space + "\"";
                }

                CogCircle circle = region as CogCircle;
                if (circle != null)
                {
                    return type + " center=" + F(circle.CenterX) + "," + F(circle.CenterY)
                        + " radius=" + F(circle.Radius)
                        + " space=\"" + space + "\"";
                }

                return type + " space=\"" + space + "\"";
            }
            catch (Exception ex)
            {
                return region.GetType().Name + " readError=" + ex.Message;
            }
        }

        private static string TransformFingerprint(CogTransform2DLinear t)
        {
            if (t == null)
                return "null";
            try
            {
                return "tx=" + F(t.TranslationX) + " ty=" + F(t.TranslationY)
                    + " rot=" + F(t.Rotation)
                    + " scale=" + F(t.ScalingX) + "," + F(t.ScalingY);
            }
            catch (Exception ex)
            {
                return "readError=" + ex.Message;
            }
        }

        private static string ImageBasicFingerprint(ICogImage image)
        {
            if (image == null)
                return "null";
            try
            {
                return image.Width + "x" + image.Height + " space=\"" + SafeString(delegate { return image.SelectedSpaceName; }) + "\"";
            }
            catch (Exception ex)
            {
                return "readError=" + ex.GetType().Name;
            }
        }

        /// <summary>训练图内容抽样哈希：宽高/格式 + 最多约 16×256 个网格像素，用于判断训练图是否被替换或改写。</summary>
        private static string ImageContentFingerprint(ICogImage image)
        {
            if (image == null)
                return "null";
            Bitmap bmp = null;
            try
            {
                string basic = ImageBasicFingerprint(image);
                bmp = image.ToBitmap();
                if (bmp == null)
                    return basic + " bitmap=null";

                PixelFormat fmt = bmp.PixelFormat;
                int bytesPerPixel = Image.GetPixelFormatSize(fmt) / 8;
                if (bytesPerPixel < 1)
                    bytesPerPixel = 1;

                Rectangle rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
                BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, fmt);
                byte[] row = new byte[Math.Abs(data.Stride)];
                uint hash = 2166136261u;
                int rows = Math.Max(1, Math.Min(16, bmp.Height));
                int cols = Math.Max(1, Math.Min(256, bmp.Width));
                try
                {
                    for (int ry = 0; ry < rows; ry++)
                    {
                        int y = rows == 1 ? 0 : (int)((long)ry * (bmp.Height - 1) / (rows - 1));
                        IntPtr src = IntPtr.Add(data.Scan0, y * data.Stride);
                        Marshal.Copy(src, row, 0, row.Length);
                        for (int rx = 0; rx < cols; rx++)
                        {
                            int x = cols == 1 ? 0 : (int)((long)rx * (bmp.Width - 1) / (cols - 1));
                            int offset = x * bytesPerPixel;
                            for (int c = 0; c < bytesPerPixel && offset + c < row.Length; c++)
                                hash = (hash ^ row[offset + c]) * 16777619u;
                        }
                    }
                }
                finally
                {
                    bmp.UnlockBits(data);
                }
                return basic + " fmt=" + fmt + " sampleHash=0x" + hash.ToString("X8");
            }
            catch (Exception ex)
            {
                return ImageBasicFingerprint(image) + " hashUnavailable=" + ex.GetType().Name + ":" + ex.Message;
            }
            finally
            {
                if (bmp != null)
                    bmp.Dispose();
            }
        }

        private static string F(double value)
        {
            return value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static string SafeName(ICogTool tool)
        {
            return SafeString(delegate { return tool.Name; });
        }

        private static string SafeString(Func<string> read)
        {
            try { return read() ?? ""; }
            catch { return "<readError>"; }
        }

        private static int SafeInt(Func<int> read, int fallback)
        {
            try { return read(); }
            catch { return fallback; }
        }

        private static bool SafeBool(Func<bool> read, bool fallback)
        {
            try { return read(); }
            catch { return fallback; }
        }
    }
}
