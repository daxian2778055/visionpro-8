using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.72 中英文本地化词典（纯托管、无 WinForms 依赖，供单测直链）。
    ///   以中文原文为键、英文译文为值：控件/提示词未命中时回退中文，保证缺词不会出现空白或乱码。
    ///   新增语言时只需再建一份词典并在 Lang 中切换；当前完整支持 zh-CN 与 En。
    /// </summary>
    public static class LanguageCatalog
    {
        private static readonly Dictionary<string, string> ZhToEn = CreateMap();
        private static readonly List<KeyValuePair<Regex, string>> DynamicRules = CreateDynamicRules();

        public static int Count
        {
            get { return ZhToEn.Count; }
        }

        /// <summary>换行统一为 \n，避免 resx(\r\n) 与代码(\n) 同一文案查不到。</summary>
        private static string Normalize(string text)
        {
            return text == null ? null : text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        private static void Add(Dictionary<string, string> map, string zh, string en)
        {
            string key = Normalize(zh);
            if (map.ContainsKey(key))
                throw new InvalidOperationException("语言词典重复键: " + key);
            map.Add(key, en);
        }

        /// <summary>精确查词；未命中返回 null（调用方回退中文）。</summary>
        public static string Translate(string zh)
        {
            if (string.IsNullOrEmpty(zh)) return null;
            string key = Normalize(zh);
            string en;
            if (ZhToEn.TryGetValue(key, out en)) return en;
            string trimmed = key.Trim();
            if (trimmed.Length > 0 && trimmed != key && ZhToEn.TryGetValue(trimmed, out en)) return en;
            return null;
        }

        /// <summary>精确查词失败后按动态模板翻译（含数字/路径等变量的提示与标签）。</summary>
        public static string TranslateDynamic(string zh)
        {
            if (string.IsNullOrEmpty(zh)) return zh;
            string direct = Translate(zh);
            if (direct != null) return direct;
            string normalized = Normalize(zh);
            // 多行复合文案（如多台相机同时断线）：先逐行翻译；逐行无命中再按整段模板匹配（如存图冲突提示）
            if (normalized.IndexOf('\n') >= 0)
            {
                string[] lines = normalized.Split('\n');
                bool any = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line)) continue;
                    string translated = TranslateDynamic(line);
                    if (!string.Equals(translated, line, StringComparison.Ordinal))
                    {
                        lines[i] = translated;
                        any = true;
                    }
                }
                if (any) return string.Join("\n", lines);
            }
            for (int i = 0; i < DynamicRules.Count; i++)
            {
                Match m = DynamicRules[i].Key.Match(normalized);
                if (m.Success) return m.Result(DynamicRules[i].Value);
            }
            return zh;
        }

        public static string Format(string zhFormat, params object[] args)
        {
            string fmt = TranslateDynamic(zhFormat);
            if (args == null || args.Length == 0) return fmt;
            try { return string.Format(CultureInfo.CurrentCulture, fmt, args); }
            catch (FormatException) { return fmt; }
        }

        public static bool HasKey(string zh)
        {
            return Translate(zh) != null;
        }

        /// <summary>只读暴露词典条目（单测校验占位符/键值完整性用）。</summary>
        public static IEnumerable<KeyValuePair<string, string>> GetEntries()
        {
            return ZhToEn;
        }

        private static List<KeyValuePair<Regex, string>> CreateDynamicRules()
        {
            var rules = new List<KeyValuePair<Regex, string>>();
            AddRule(rules, @"^(\d+)使用中$", "${1} In use");
            AddRule(rules, @"^(\d+)屏蔽中$", "${1} Disabled");
            AddRule(rules, @"^产品类型:相机(\d+)$", "Product type: Camera ${1}");
            AddRule(rules, @"^相机(\d+) 待机$", "Camera ${1} standby");
            AddRule(rules, @"^帧率 (\d+) fps$", "FPS ${1} fps");
            AddRule(rules, @"^帧率 (\d+) fps（采(\d+)）$", "FPS ${1} fps (acq ${2})");
            AddRule(rules, @"^（采(\d+)）$", " (acq ${1})");
            AddRule(rules, @"^切换流程(\d+):(.*)成功$", "Switching flow ${1}: ${2} succeeded");
            AddRule(rules, @"^切换流程(\d+):(.*)失败$", "Switching flow ${1}: ${2} failed");
            AddRule(rules, @"^切换流程(\d+):(.*)$", "Switching flow ${1}:${2}");
            AddRule(rules, @"^参数:(.*)写入数值(.*)成功$", "Parameter: ${1} write value ${2} succeeded");
            AddRule(rules, @"^切换方案(\d+):?(.*)$", "Switching scheme ${1}${2}");
            AddRule(rules, @"^触发切换(\d+)$", "Trigger switch ${1}");
            AddRule(rules, @"^相机(\d+)标定成功$", "Camera ${1} calibrated successfully");
            AddRule(rules, @"^端口号：(.*)$", "Port: ${1}");
            AddRule(rules, @"^波特率：(.*)$", "Baud rate: ${1}");
            AddRule(rules, @"^数据位：(.*)$", "Data bits: ${1}");
            AddRule(rules, @"^停止位：(.*)$", "Stop bits: ${1}");
            AddRule(rules, @"^校验[:：](.*)$", "Parity: ${1}");
            AddRule(rules, @"^相机(\d+)未打开，无法触发$", "Camera ${1} is not open, cannot trigger");
            AddRule(rules, @"^相机(\d+)未开始采集，请先启动采集再触发$", "Camera ${1} is not acquiring. Start acquisition before triggering");
            AddRule(rules, @"^相机(\d+)触发失败\(0x80000203 无权限\)：.*$",
                "Camera ${1} trigger failed (0x80000203 access denied): the camera is occupied by another program or a stale session. Restart the software and make sure no other program is using the camera");
            AddRule(rules, @"^相机(\d+)触发失败：相机未处于触发模式或未在采集中，请先开启软触发并启动采集$",
                "Camera ${1} trigger failed: the camera is not in trigger mode or not acquiring. Enable soft trigger and start acquisition first");
            AddRule(rules, @"^相机(\d+)触发失败$", "Camera ${1} trigger failed");
            AddRule(rules, @"^以下相机打开失败（0x80000203）：(.*)$", "The following cameras failed to open (0x80000203):${1}");
            AddRule(rules, @"^相机(\d+)打开失败!(.*)$", "Camera ${1} failed to open!${2}");
            AddRule(rules, @"^相机(\d+)打开失败: Error =80000203\n可能原因：\n1\) 相机IP与电脑网卡不在同一网段（请为网卡添加相机网段的IP，或用MVS将相机IP改为与电脑同网段）；\n2\) 相机被其他程序占用（请关闭海康MVS客户端、Vision Studio等）；\n3\) 上次程序异常退出后 GigE 会话残留，约需60秒释放，请稍候重试。$",
                "Camera ${1} failed to open: Error =80000203\nPossible causes:\n1) The camera IP is not on the same subnet as the PC NIC (add a camera-subnet IP to the NIC, or use MVS to change the camera IP to the PC subnet);\n2) The camera is occupied by another program (close Hikvision MVS client, Vision Studio, etc.);\n3) A GigE session remains from the previous abnormal exit; it takes about 60 seconds to release. Please try again later.");
            AddRule(rules, @"^以下相机打开失败（0x80000203）：(.*)\n可能原因：\n1\) 相机IP与电脑网卡不在同一网段（请为网卡添加相机网段的IP，或用MVS将相机IP改为与电脑同网段）；\n2\) 相机被其他程序占用（请关闭海康MVS客户端、Vision Studio等）；\n3\) 上次程序异常退出后 GigE 会话残留，约需60秒释放（请等待1分钟后点击""打开相机""重试）。$",
                "The following cameras failed to open (0x80000203):${1}\nPossible causes:\n1) The camera IP is not on the same subnet as the PC NIC (add a camera-subnet IP to the NIC, or use MVS to change the camera IP to the PC subnet);\n2) The camera is occupied by another program (close Hikvision MVS client, Vision Studio, etc.);\n3) A GigE session remains from the previous abnormal exit; it takes about 60 seconds to release (wait about 1 minute, then click \"Open Camera\" to retry).");
            AddRule(rules, @"^相机(\d+)连接检查失败，无法开始采集$", "Camera ${1} connection check failed; cannot start acquisition");
            AddRule(rules, @"^保存方案成功!（已停止运行，请重新开始检测）$", "Scheme saved successfully! (Stopped, please restart inspection)");
            AddRule(rules, @"^保存方案失败！落位异常，请按消息中的 \.bak 备份核对并恢复原方案：\n(.*)$",
                "Failed to save scheme! Restore failed; check the .bak backup mentioned in the message and restore the original scheme:\n${1}");
            AddRule(rules, @"^保存方案失败！原方案文件未被改动。\n方案中仍有已释放的图像引用（多为模板训练图或工具运行图），请重新训练相关模板后立即保存。\n(.*)$",
                "Failed to save scheme! The original scheme file was not modified.\nThe scheme still contains released image references (usually template training images or tool run images). Retrain the related templates and save again immediately.\n${1}");
            AddRule(rules, @"^保存方案失败！原方案文件未被改动，上一版已备份到：(.*)。\n(.*)$",
                "Failed to save scheme! The original scheme file was not modified. The previous version was backed up to: ${1}.\n${2}");
            AddRule(rules, @"^保存方案失败！原方案文件未被改动。\n(.*)$",
                "Failed to save scheme! The original scheme file was not modified.\n${1}");
            AddRule(rules, @"^另存为失败！落位异常，请按消息中的 \.bak 备份核对并恢复：\n(.*)$",
                "Save as failed! Restore failed; check the .bak backup mentioned in the message and restore:\n${1}");
            AddRule(rules, @"^另存为失败！目标文件未被改动，上一版备份在：(.*)。\n(.*)$",
                "Save as failed! The target file was not modified. The previous version was backed up to: ${1}.\n${2}");
            AddRule(rules, @"^另存为失败！目标文件未被改动。\n(.*)$",
                "Save as failed! The target file was not modified.\n${1}");
            AddRule(rules, @"^把相机(\d+) 的存图目录“(.*)”应用到全部 (\d+) 台相机？\n（留空表示不增加这一层）$",
                "Apply camera ${1}'s folder \"${2}\" to all ${3} cameras?\n(Leave empty to skip this level)");
            AddRule(rules, @"^根目录所在磁盘/共享不存在：(.*)$", "Root drive/share does not exist: ${1}");
            AddRule(rules, @"^相机(\d+) 的每产品张数必须是 1-(\d+) 的整数。$",
                "Camera ${1} slots per product must be an integer between 1 and ${2}.");
            AddRule(rules, @"^预览失败：(.*)$", "Preview failed: ${1}");
            AddRule(rules, @"^打开目录失败：(.*)$", "Failed to open folder: ${1}");
            AddRule(rules, @"^保存存图设置失败：(.*)$", "Failed to save image settings: ${1}");
            AddRule(rules, @"^存图设置保存失败：(.*)$", "Failed to save image settings: ${1}");
            AddRule(rules, @"^通道名已存在：(.*)$", "Channel name already exists: ${1}");
            AddRule(rules, @"^错误：(.*)$", "Error: ${1}");
            AddRule(rules, @"^接收数据在：(.*)$", "Received data saved to: ${1}");
            AddRule(rules, @"^文件打开错误！(.*)$", "Failed to open file! ${1}");
            AddRule(rules, @"^相机(\d+) 与前面某台相机会写出同一个文件：(.*)\n两台相机会互相覆盖，请改掉其中一台的存图目录或存图名称。\n（\\ / : \* \? "" < > \| 等非法字符存图时会替换成 _）$",
                "Camera ${1} would write the same file as another camera: ${2}\nThe two cameras will overwrite each other. Change the save folder or file name of one camera.\n(Invalid characters such as \\ / : * ? \" < > | are replaced with _ when saving)");
            AddRule(rules, @"^反馈通道「(.*)」已绑定到相机(\d+)，两相机绑同一通道会互相覆盖数据，请选择其它通道。$",
                "Feedback channel \"${1}\" is already bound to camera ${2}. Two cameras bound to the same channel will overwrite each other's data. Please choose another channel.");
            AddRule(rules, @"^同一台设备只允许一个通道控制方案切换。\n当前已启用：(.*)\n请先关闭该通道的相机10使能，再启用本通道。$",
                "Only one channel on the same device may control scheme switching.\nCurrently enabled: ${1}\nDisable camera 10 for that channel first, then enable this channel.");
            AddRule(rules, @"^载图触发串重复，无法确定切换目标：(.*)\n\n请修改重复的载图串后再保存。$",
                "Duplicate scheme trigger strings, cannot determine the switch target:${1}\n\nFix the duplicate scheme strings before saving.");
            AddRule(rules, @"^载图串存在前缀关系，分包时会误切方案：(.*)\n\n无分隔符协议下前缀串无法区分（如 ""1"" 与 ""12""），请改用互不为前缀的载图串后再保存。$",
                "Scheme trigger strings have a prefix relationship and may switch schemes incorrectly when splitting packets:${1}\n\nUnder protocols without delimiters, prefix strings cannot be distinguished (e.g. \"1\" and \"12\"). Use trigger strings that are not prefixes of each other and save again.");
            AddRule(rules, @"^载图串存在前缀关系，分包时会误切方案：(.*)\n\n这些载图串已暂停自动切换（fail-safe），请修正为互不为前缀的触发串后重新保存。$",
                "Scheme trigger strings have a prefix relationship and may switch schemes incorrectly when splitting packets:${1}\n\nAutomatic switching for these strings is paused (fail-safe). Fix them to trigger strings that are not prefixes of each other and save again.");
            AddRule(rules, @"^载图串过长（第(\d+)行 \[(.*)\] GB2312 字节数超过串口帧上限 (\d+)），运行期永远凑不齐、不会触发。\n\n请缩短该载图串后再保存。$",
                "Scheme trigger string is too long (row ${1} [${2}], GB2312 bytes exceed the serial frame limit ${3}); it will never be completed at runtime and will never trigger.\n\nShorten this trigger string and save again.");
            AddRule(rules, @"^载图串与相机触发串冲突：(.*)\n\n请修改冲突的载图串或相机触发串后再保存。$",
                "Scheme trigger string conflicts with a camera trigger string:${1}\n\nFix the conflicting scheme trigger string or camera trigger string and save again.");
            AddRule(rules, @"^配置未完整保存：(.*)\n\n部分键可能已写入，请确认 test\.ini 未被占用/只读后重新保存。$",
                "Configuration was not fully saved: ${1}\n\nSome keys may have been written. Make sure test.ini is not in use or read-only, then save again.");
            AddRule(rules, @"^该授权串已过期（到期日 (.*)），请更换新的授权串。$",
                "This activation code has expired (expiry date ${1}). Please use a new activation code.");
            AddRule(rules, @"^系统日期异常（(.*)），请先校准系统时间后再解码。$",
                "System date is abnormal (${1}). Calibrate the system time before activation.");
            AddRule(rules, @"^CCD相机(\d)-(\d)$", "CCD Camera ${1}-${2}");
            AddRule(rules, @"^(.*?)相机(\d+)断线$", "${1}Camera ${2} offline");
            AddRule(rules, @"^保存模板失败\(需按 \.bak 恢复\):(.*)$", "Failed to save template (restore from .bak if needed):${1}");
            AddRule(rules, @"^保存模板失败:(.*)$", "Failed to save template:${1}");
            AddRule(rules, @"^当前版本：v(.*)$", "Current version: v${1}");
            AddRule(rules, @"^发布日期：(.*)$", "Release date: ${1}");
            AddRule(rules, @"^所属仓库：(.*)$", "Repository: ${1}");
            AddRule(rules, @"^仓库标签：(.*)$", "Repository tag: ${1}");
            AddRule(rules, @"^程序生成时间：(.*)$", "Build time: ${1}");
            AddRule(rules, @"^通道读取失败.*$", "Channel read failed");
            return rules;
        }

        private static void AddRule(List<KeyValuePair<Regex, string>> rules, string pattern, string replacement)
        {
            rules.Add(new KeyValuePair<Regex, string>(
                new Regex(pattern, RegexOptions.Compiled | RegexOptions.Singleline), replacement));
        }

        private static Dictionary<string, string> CreateMap()
        {
            var m = new Dictionary<string, string>(StringComparer.Ordinal);

            // ================= 主界面（Form1.resx / 代码动态）=================
            Add(m, "版本", "Version");
            Add(m, "保存", "Save");
            Add(m, "保存参数", "Save parameters");
            Add(m, "标定", "Calibration");
            Add(m, "不输出", "No output");
            Add(m, "菜单", "Menu");
            Add(m, "参数", "Parameters");
            Add(m, "测试输出", "Test output");
            Add(m, "查找设备", "Find devices");
            Add(m, "超时监控:", "Timeout monitor:");
            Add(m, "超时NG:", "Timeout NG:");
            Add(m, "触发", "Trigger");
            Add(m, "触发模式:triggerMode", "Trigger mode: triggerMode");
            Add(m, "触发拍照", "Trigger capture");
            Add(m, "触发设置", "Trigger settings");
            Add(m, "触发字符:triggerZifu", "Trigger string: triggerZifu");
            Add(m, "串口使能", "Serial enabled");
            Add(m, "串口输出", "Serial output");
            Add(m, "串口输出：serial", "Serial output: serial");
            Add(m, "存图测试", "Save test");
            Add(m, "存图禁止", "Save disabled");
            Add(m, "存图设置", "Save image settings");
            Add(m, "存图使能", "Save enabled");
            Add(m, "存图释放", "Save release");
            Add(m, "存图限制", "Save limit");
            Add(m, "存NG图", "Save NG image");
            Add(m, "存OK图", "Save OK image");
            Add(m, "打开", "Open");
            Add(m, "打开参数调整界面", "Open parameter adjustment");
            Add(m, "打开日志界面", "Open log window");
            Add(m, "打开设备", "Open device");
            Add(m, "大华相机(IO线号偏移)", "Dahua camera (IO line offset)");
            Add(m, "登录", "Login");
            Add(m, "顶", "Top");
            Add(m, "底", "Bottom");
            Add(m, "发送", "Send");
            Add(m, "分流程", "Sub-flow");
            Add(m, "覆盖字号", "Overlay font size");
            Add(m, "覆盖字色", "Overlay font color");
            Add(m, "工具记录", "Tool records");
            Add(m, "关闭监控", "Close monitor");
            Add(m, "关闭设备", "Close device");
            Add(m, "毫秒", "ms");
            Add(m, "获取", "Get");
            Add(m, "获取参数", "Get parameters");
            Add(m, "记录：ji", "Record: ji");
            Add(m, "间隔", "Interval");
            Add(m, "监控画面", "Monitor view");
            Add(m, "监控界面", "Monitor UI");
            Add(m, "解密", "Activate");
            Add(m, "开始采集", "Start acquisition");
            Add(m, "连续运行", "Continuous run");
            Add(m, "另存为", "Save as");
            Add(m, "流程耗时封", "Flow time");
            Add(m, "欧姆龙Fins", "Omron Fins");
            Add(m, "配置窗", "Config window");
            Add(m, "曝光", "Exposure");
            Add(m, "曝光：baoguang", "Exposure: baoguang");
            Add(m, "清空", "Clear");
            Add(m, "清零", "Zero");
            Add(m, "缺陷界面", "Defect UI");
            Add(m, "软触发", "Soft trigger");
            Add(m, "软触发一次", "Soft trigger once");
            Add(m, "软件", "Software");
            Add(m, "三菱Fx编程口", "Mitsubishi FX program port");
            Add(m, "设置", "Settings");
            Add(m, "设置参数", "Set parameters");
            Add(m, "使能", "Enable");
            Add(m, "使用设备个数", "Devices in use");
            Add(m, "使用相机数：", "Camera count:");
            Add(m, "输出1：Output", "Output 1: Output");
            Add(m, "输出2：Output1", "Output 2: Output1");
            Add(m, "输出方式", "Output mode");
            Add(m, "输出取反", "Invert output");
            Add(m, "输出取正", "Normal output");
            Add(m, "输出时间", "Output timing");
            Add(m, "输出延时", "Output delay");
            Add(m, "数据", "Data");
            Add(m, "数据记录", "Data records");
            Add(m, "数据库:shujuku", "Database: shujuku");
            Add(m, "数据库：shujuku", "Database: shujuku");
            Add(m, "数据长度:changdu", "Data length: changdu");
            Add(m, "刷新时间：", "Refresh time:");
            Add(m, "特殊:jiajuhao", "Special: jiajuhao");
            Add(m, "添加", "Add");
            Add(m, "填入参数", "Fill parameters");
            Add(m, "停止", "Stop");
            Add(m, "停止采集", "Stop acquisition");
            Add(m, "通讯触发", "Comm trigger");
            Add(m, "通讯接收:jieshou", "Comm receive: jieshou");
            Add(m, "通讯接收：", "Comm receive:");
            Add(m, "通讯界面", "Comm UI");
            Add(m, "统计释放", "Stats release");
            Add(m, "统计限制", "Stats limit");
            Add(m, "图片", "Image");
            Add(m, "显示", "Show");
            Add(m, "隐藏", "Hide");
            Add(m, "显示频率(Hz)", "Display rate (Hz)");
            Add(m, "显示原图(不渲染)", "Show raw image (no render)");
            Add(m, "相机", "Camera");
            Add(m, "相机1", "Camera 1");
            Add(m, "相机2", "Camera 2");
            Add(m, "相机3", "Camera 3");
            Add(m, "相机4", "Camera 4");
            Add(m, "相机5", "Camera 5");
            Add(m, "相机6", "Camera 6");
            Add(m, "相机7", "Camera 7");
            Add(m, "相机8", "Camera 8");
            Add(m, "相机9", "Camera 9");
            Add(m, "相机1：", "Camera 1:");
            Add(m, "相机2：", "Camera 2:");
            Add(m, "相机3：", "Camera 3:");
            Add(m, "相机4：", "Camera 4:");
            Add(m, "小智视觉", "XiaoZhi Vision");
            Add(m, "协议：modbustcp", "Protocol: modbustcp");
            Add(m, "性能统计打印", "Print performance stats");
            Add(m, "选颜色", "Pick color");
            Add(m, "渲染禁止", "Render disabled");
            Add(m, "渲染使能", "Render enabled");
            Add(m, "延时启动相机：", "Camera start delay:");
            Add(m, "运行", "Run");
            Add(m, "运行中", "Running");
            Add(m, "在线设备数量", "Online devices");
            Add(m, "增益", "Gain");
            Add(m, "帧率", "FPS");
            Add(m, "帧率：", "FPS:");
            Add(m, "注销", "Logout");
            Add(m, "自动(按原配置)", "Auto (original config)");
            Add(m, "自动曝光：buchang", "Auto exposure: buchang");
            Add(m, "fins输出：fins", "Fins output: fins");
            Add(m, "fins输入:fins", "Fins input: fins");
            Add(m, "IO禁止", "IO disabled");
            Add(m, "IO使能", "IO enabled");
            Add(m, "IO输出", "IO output");
            Add(m, "ModbusTCP(配置窗)", "ModbusTCP (config window)");
            Add(m, "ModbusTCP输出", "ModbusTCP output");
            Add(m, "NG提示：tishi", "NG prompt: tishi");
            Add(m, "ROI设置", "ROI settings");
            Add(m, "TCP使能", "TCP enabled");
            Add(m, "TCP输出", "TCP output");
            Add(m, "TCP输出：tcp", "TCP output: tcp");
            Add(m, "使用中", "In use");
            Add(m, "屏蔽中", "Disabled");
            Add(m, "1使用中", "1 In use");
            Add(m, "2使用中", "2 In use");
            Add(m, "3使用中", "3 In use");
            Add(m, "4使用中", "4 In use");
            Add(m, "5使用中", "5 In use");
            Add(m, "6使用中", "6 In use");
            Add(m, "7使用中", "7 In use");
            Add(m, "8使用中", "8 In use");
            Add(m, "最近5次记录", "Last 5 records");
            Add(m, "只显示最近 5 次", "Show last 5 only");
            Add(m, "产品类型:相机", "Product type: Camera");
            Add(m, "产品类型:相机1", "Product type: Camera 1");
            Add(m, "产品类型:相机2", "Product type: Camera 2");
            Add(m, "产品类型:相机3", "Product type: Camera 3");
            Add(m, "产品类型:相机4", "Product type: Camera 4");
            Add(m, "产品类型:相机5", "Product type: Camera 5");
            Add(m, "产品类型:相机6", "Product type: Camera 6");
            Add(m, "产品类型:相机7", "Product type: Camera 7");
            Add(m, "产品类型:相机8", "Product type: Camera 8");
            Add(m, "检测数:", "Inspected:");
            Add(m, "OK数:", "OK count:");
            Add(m, "NG数:", "NG count:");
            Add(m, "合格率:", "Pass rate:");
            Add(m, "图片显示", "Image display");
            Add(m, "图片显示1", "Image display 1");
            Add(m, "图片显示2", "Image display 2");
            Add(m, "图片显示3", "Image display 3");
            Add(m, "图片显示4", "Image display 4");
            Add(m, "丢帧率", "Drop rate");
            Add(m, "检测中", "Inspecting");
            Add(m, "待机", "Standby");
            Add(m, "像素X", "Pixel X");
            Add(m, "像素Y", "Pixel Y");
            Add(m, "实际X", "Actual X");
            Add(m, "实际Y", "Actual Y");
            Add(m, "流程", "Flow");
            Add(m, "无流程", "No flow");
            Add(m, "无", "None");
            Add(m, "是", "Yes");
            Add(m, "否", "No");
            Add(m, "未知", "Unknown");
            Add(m, "空", "Empty");
            Add(m, "成功", "Success");
            Add(m, "失败", "Failed");
            Add(m, "提示", "Notice");
            Add(m, "错误", "Error");
            Add(m, "警告", "Warning");
            Add(m, "询问", "Question");
            Add(m, "退出提示", "Exit prompt");
            Add(m, "保存方案", "Save scheme");
            Add(m, "保存方案失败", "Failed to save scheme");
            Add(m, "加载方案失败", "Failed to load scheme");
            Add(m, "方案加载失败", "Scheme load failed");
            Add(m, "方案已损坏", "Scheme corrupted");
            Add(m, "方案切换中止", "Scheme switch aborted");
            Add(m, "方案装载失败", "Scheme mount failed");
            Add(m, "模板", "Template");
            Add(m, "模版匹配", "Template matching");
            Add(m, "定位", "Positioning");
            Add(m, "斑点", "Blob");
            Add(m, "检测", "Inspection");
            Add(m, "存图", "Save image");
            Add(m, "触发失败", "Trigger failed");
            Add(m, "相机打开成功", "Camera opened");
            Add(m, "相机打开失败", "Failed to open camera");
            Add(m, "未打开，请先打开相机", "Not open. Open the camera first");
            Add(m, "未打开，无法触发", "Not open, cannot trigger");
            Add(m, "已打开", "Opened");
            Add(m, "未连接（网络断开），无法开始采集", "Not connected (network down), cannot start acquisition");
            Add(m, "无可用相机设备，跳过打开（启动中不弹窗）", "No camera device available, skip opening (no popup during startup)");
            Add(m, "请选择图片", "Please select an image");
            Add(m, "请输入参数名", "Please enter a parameter name");
            Add(m, "参数名重复", "Duplicate parameter name");
            Add(m, "参数添加成功", "Parameter added");
            Add(m, "参数:", "Parameters:");
            Add(m, "保存方案成功!", "Scheme saved successfully!");
            Add(m, "（已停止运行，请重新开始检测）", "(Stopped, please restart inspection)");
            Add(m, "保存中止", "Save aborted");
            Add(m, "解码结束，请重启软件!", "Activation completed. Please restart the software!");
            Add(m, "解码失败", "Activation failed");
            Add(m, "解码失败：", "Activation failed: ");
            Add(m, "授权串格式错误，请核对后重试。", "Invalid activation code. Please check and try again.");
            Add(m, "没有连接到相机！", "No camera connected!");
            Add(m, "将要关闭检测，是否继续？", "Detection will be closed. Continue?");
            Add(m, "方案未加载成功，无法运行检测！请先检查方案文件。", "Scheme not loaded. Cannot run inspection! Check the scheme file first.");
            Add(m, "方案文件加载失败，请检查方案路径配置：", "Failed to load scheme file. Check the scheme path:");
            Add(m, "检测线程卡死，方案切换已中止（当前方案未变）。检测恢复后将自动重试。",
                "Inspection thread is stuck. Scheme switch aborted (current scheme unchanged). Will retry after recovery.");
            Add(m, "检测线程未排空，保存已中止。请稍后重试或重启软件。",
                "Inspection thread did not drain. Save aborted. Try again later or restart the software.");
            Add(m, "软件剩余时间1天，请联系厂家!", "1 day of license remaining. Please contact the supplier!");
            Add(m, "加密中", "Activating");
            Add(m, "以下相机打开失败（0x80000203）：", "The following cameras failed to open (0x80000203):");
            Add(m, "相机1标定成功", "Camera 1 calibrated successfully");
            Add(m, "相机2标定成功", "Camera 2 calibrated successfully");

            // ================= 公共 / 登录 / 版本 / 日志 =================
            Add(m, "厂家", "Factory");
            Add(m, "操作工", "Operator");
            Add(m, "未登录", "Not logged in");
            Add(m, "登录名：", "User name:");
            Add(m, "密码：", "Password:");
            Add(m, "厂家登录成功!", "Factory login successful!");
            Add(m, "操作工登录成功!", "Operator login successful!");
            Add(m, "密码不正确!", "Incorrect password!");
            Add(m, "请选择有效的用户名！", "Please select a valid user!");
            Add(m, "版本信息", "Version info");
            Add(m, "工业视觉检测软件 · 版本信息", "Industrial Vision Inspection Software · Version Info");
            Add(m, "版本时间线：", "Version timeline:");
            Add(m, "当前版本：v1.0.0", "Current version: v1.0.0");
            Add(m, "发布日期：0000-00-00", "Release date: 0000-00-00");
            Add(m, "所属仓库：-", "Repository: -");
            Add(m, "仓库标签：-", "Repository tag: -");
            Add(m, "程序生成时间：-", "Build time: -");
            Add(m, "确定", "OK");
            Add(m, "错误日志", "Error log");
            Add(m, "年", "Year");
            Add(m, "月", "Month");
            Add(m, "日", "Day");
            Add(m, "程序已启动！请不要启动多个程序", "The program is already running. Do not start multiple instances.");
            Add(m, "程序发生未处理的异常，详细信息已写入日志文件与崩溃转储",
                "An unhandled exception occurred. Details have been written to the log file and crash dump.");
            Add(m, "程序异常", "Program error");
            Add(m, "界面操作发生异常，详细信息已写入日志文件",
                "A UI operation error occurred. Details have been written to the log file.");
            Add(m, "入口点异常", "Startup error");

            // ================= Form3 串口/协议 =================
            Add(m, "16进制", "Hex");
            Add(m, "串口设置", "Serial settings");
            Add(m, "创建服务器", "Create server");
            Add(m, "打开串口", "Open serial port");
            Add(m, "关闭串口", "Close serial port");
            Add(m, "读:", "Read:");
            Add(m, "读测试", "Read test");
            Add(m, "发送数据", "Send data");
            Add(m, "复位", "Reset");
            Add(m, "接收数据", "Receive data");
            Add(m, "停止接收", "Stop receiving");
            Add(m, "链接服务器", "Connect server");
            Add(m, "路径:", "Path:");
            Add(m, "切换方式:", "Switch mode:");
            Add(m, "取反", "Invert");
            Add(m, "无协议", "No protocol");
            Add(m, "写:", "Write:");
            Add(m, "写测试", "Write test");
            Add(m, "字符串:", "String:");
            Add(m, "Modbus参数", "Modbus parameters");
            Add(m, "方案表(≤100)", "Scheme table (≤100)");
            Add(m, "方案表（最多 100 行；前 8 行与界面文本框双向同步）", "Scheme table (up to 100 rows; first 8 rows sync with the UI text boxes)");
            Add(m, "载图串", "Scheme key");
            Add(m, "方案路径", "Scheme path");
            Add(m, "双击单元格选择 .vpp 文件（也可点下方“选择 vpp…”）", "Double-click a cell to choose a .vpp file (or click \"Select vpp...\" below)");
            Add(m, "存图目录用的产品编码取哪个通讯通道的实时值；默认“跟随触发值”= 字符串触发用触发串、其余用 triggerZifu。",
                "Which communication channel's realtime value to use as the product code for the save folder; default \"Follow trigger value\" = trigger string for string triggers, otherwise triggerZifu.");
            Add(m, "添加方案行", "Add scheme row");
            Add(m, "删除选中行", "Delete selected row");
            Add(m, "选择 vpp…", "Select vpp...");
            Add(m, "保存方案表到配置", "Save scheme table to config");
            Add(m, "统计模式：", "Statistics mode:");
            Add(m, "单输出", "Single output");
            Add(m, "双输出", "Dual output");
            Add(m, "奇", "Odd");
            Add(m, "偶", "Even");
            Add(m, "宿主窗体未接保存逻辑。", "The host form has no save handler.");
            Add(m, "保存方案表", "Save scheme table");
            Add(m, "请先选中要设置路径的方案行。", "Please select a scheme row first.");
            Add(m, "选择 vpp", "Select vpp");
            Add(m, "方案表", "Scheme table");
            Add(m, "发送文件成功！", "File sent successfully!");
            Add(m, "接收线程正在停止，请稍候再试", "The receive thread is stopping. Try again later.");
            Add(m, "请打开串口!", "Please open the serial port!");
            Add(m, "Tcpclient连接失败", "TCP client connection failed");
            Add(m, "串口连接失败", "Serial port connection failed");
            Add(m, "Tcpclient,未连接发送合格取消", "TCP client not connected, OK send cancelled");
            Add(m, "Tcpclient,发送合格失败", "TCP client failed to send OK");
            Add(m, "Tcpclient,未连接发送不合格取消", "TCP client not connected, NG send cancelled");
            Add(m, "Tcpclient,发送不合格失败", "TCP client failed to send NG");
            Add(m, "串口,发送合格失败", "Serial port failed to send OK");
            Add(m, "串口,发送NG失败", "Serial port failed to send NG");
            Add(m, "请先设置串口!通讯", "Please configure the serial port first! Comm");
            Add(m, "请先设置串口!RS232串口通讯", "Please configure the serial port first! RS232 serial communication");
            Add(m, "请先打开串口！", "Please open the serial port first!");
            Add(m, "请先设置串口!", "Please configure the serial port first!");
            Add(m, "请选择要发送的文件！", "Please select a file to send!");
            Add(m, "文件打开错误！", "Failed to open file!");
            Add(m, "配置未完整保存：", "Configuration was not fully saved: ");
            Add(m, "载图串冲突", "Scheme key conflict");
            Add(m, "载图串前缀冲突", "Scheme key prefix conflict");
            Add(m, "载图串超长", "Scheme key too long");
            Add(m, "触发串冲突", "Trigger string conflict");
            Add(m, "提示信息", "Notice");
            Add(m, "RS232串口通讯", "RS232 serial communication");
            Add(m, "c#串口通讯", "C# serial communication");

            // ================= FormModbus / RTU / Omron / Melsec =================
            Add(m, "反馈", "Feedback");
            Add(m, "心跳", "Heartbeat");
            Add(m, "心跳：", "Heartbeat:");
            Add(m, "返回值", "Return value");
            Add(m, "数据绑定", "Data binding");
            Add(m, "数据配置", "Data configuration");
            Add(m, "保存失败", "Save failed");
            Add(m, "绑定冲突", "Binding conflict");
            Add(m, "方案切换配置冲突", "Scheme switch config conflict");
            Add(m, "配置未完整保存：部分键可能已写入，请检查 ini 权限/占用后重试。",
                "Configuration was not fully saved: some keys may have been written. Check ini permissions/locking and try again.");
            Add(m, "请设置此段数据的名称", "Please set a name for this data block");
            Add(m, "数据不完整", "Incomplete data");
            Add(m, "数据有重叠", "Data overlaps");
            Add(m, "数据地址超出限定范围", "Data address out of range");
            Add(m, "数据长度设置错误", "Invalid data length");
            Add(m, "数据组数不能超过10组", "Cannot exceed 10 data groups");
            Add(m, "极速写入", "Fast write");
            Add(m, "写操作已降级为逐地址写入(FC06)", "Write degraded to per-address write (FC06)");
            Add(m, "勾选：独立长连接极速写(xie_wu)，不占用轮询连接。\n取消：走 HSL 安全写(xie)。设置自动保存。",
                "Checked: independent long connection fast write (xie_wu), does not occupy the polling connection.\nUnchecked: HSL safe write (xie). Setting is saved automatically.");
            Add(m, "已发送", "Sent");
            Add(m, "发送失败", "Send failed");
            Add(m, "报文：", "Message:");
            Add(m, "报文读取", "Message read");
            Add(m, "报文读取测试，此处需要填入完整的16进制报文字符串", "Message read test: enter the complete hexadecimal message string");
            Add(m, "报文读取测试，此处需要填入16进制报文字符串，不用写CRC校验", "Message read test: enter the hexadecimal message string without CRC");
            Add(m, "单数据读取测试", "Single data read test");
            Add(m, "单数据写入测试", "Single data write test");
            Add(m, "地址:", "Address:");
            Add(m, "地址：", "Address:");
            Add(m, "地址示例：", "Address example:");
            Add(m, "端口号：", "Port:");
            Add(m, "站号：", "Station:");
            Add(m, "Ip地址：", "IP address:");
            Add(m, "用户名：", "User name:");
            Add(m, "名称:", "Name:");
            Add(m, "长度", "Length");
            Add(m, "长度:", "Length:");
            Add(m, "长度：", "Length:");
            Add(m, "值：", "Value:");
            Add(m, "结果：", "Result:");
            Add(m, "起始地址", "Start address");
            Add(m, "首地址从0开始", "Start address begins at 0");
            Add(m, "轮询时间", "Polling interval");
            Add(m, "轮询使能", "Polling enabled");
            Add(m, "连接", "Connect");
            Add(m, "断开连接", "Disconnect");
            Add(m, "清除", "Clear");
            Add(m, "确认", "Confirm");
            Add(m, "切换：", "Switch:");
            Add(m, "批量读取", "Batch read");
            Add(m, "批量读取测试", "Batch read test");
            Add(m, "线圈读取", "Coil read");
            Add(m, "线圈写入", "Coil write");
            Add(m, "离散输入读取", "Discrete input read");
            Add(m, "字符串读取", "String read");
            Add(m, "字符串写入", "String write");
            Add(m, "字符串颠倒", "Reverse string");
            Add(m, "注意：值的字符串需要能转化成对应的数据类型", "Note: the value string must be convertible to the target data type");
            Add(m, "压力测试，快速读写3000次", "Stress test: rapid read/write 3000 times");
            Add(m, "1拖多需重启软件", "Restart the software after changing 1-to-many mode");
            Add(m, "(当服务器是hsl构建的服务器时，支持账户名密码登录，过滤掉不安全的连接)",
                "(When the server is built with HSL, user name and password login is supported to filter insecure connections)");
            Add(m, "Modbus Tcp访问Demo", "Modbus TCP access demo");
            Add(m, "Modbus Rtu访问Demo", "Modbus RTU access demo");
            Add(m, "欧姆龙PLC访问Demo", "Omron PLC access demo");
            Add(m, "三菱PLC访问Demo", "Mitsubishi PLC access demo");
            Add(m, "modbustcp使能", "modbustcp enabled");
            Add(m, "FINS使能", "FINS enabled");
            Add(m, "本机网络号：", "Local network number:");
            Add(m, "PLC单元号：", "PLC unit number:");
            Add(m, "针对M,X,Y,L,V,B", "For M,X,Y,L,V,B");
            Add(m, "针对M,X,Y,S,T,C", "For M,X,Y,S,T,C");
            Add(m, "波特率：", "Baud rate:");
            Add(m, "奇偶：", "Parity:");
            Add(m, "数据位：", "Data bits:");
            Add(m, "停止位：", "Stop bits:");
            Add(m, "Com口：", "COM port:");
            Add(m, "bool读取", "bool read");
            Add(m, "bool写入", "bool write");
            Add(m, "int读取", "int read");
            Add(m, "int写入", "int write");
            Add(m, "short读取", "short read");
            Add(m, "short写入", "short write");
            Add(m, "long读取", "long read");
            Add(m, "long写入", "long write");
            Add(m, "float读取", "float read");
            Add(m, "float写入", "float write");
            Add(m, "double读取", "double read");
            Add(m, "double写入", "double write");
            Add(m, "uint读取", "uint read");
            Add(m, "uint写入", "uint write");
            Add(m, "ushort读取", "ushort read");
            Add(m, "ushort写入", "ushort write");
            Add(m, "ulong读取", "ulong read");
            Add(m, "ulong写入", "ulong write");
            Add(m, "位读取", "Bit read");
            Add(m, "位写入", "Bit write");
            Add(m, "相机5：", "Camera 5:");
            Add(m, "相机6：", "Camera 6:");
            Add(m, "相机7：", "Camera 7:");
            Add(m, "相机8：", "Camera 8:");
            Add(m, "相机一", "Camera 1");
            Add(m, "相机二", "Camera 2");
            Add(m, "相机三", "Camera 3");
            Add(m, "相机四", "Camera 4");
            Add(m, "相机五", "Camera 5");
            Add(m, "相机六", "Camera 6");
            Add(m, "相机七", "Camera 7");
            Add(m, "相机八", "Camera 8");

            // ================= Form9 模板训练 / Form7 MES / SubSet =================
            Add(m, "训练新模式成功", "New model trained successfully");
            Add(m, "训练新模式失败", "Failed to train new model");
            Add(m, "训练成功", "Training succeeded");
            Add(m, "训练失败", "Training failed");
            Add(m, "保存模板成功", "Template saved successfully");
            Add(m, "加载模板成功", "Template loaded successfully");
            Add(m, "加载模板失败", "Failed to load template");
            Add(m, "保存当前训练", "Save current training");
            Add(m, "加载模板", "Load template");
            Add(m, "默认模板名：", "Default template name:");
            Add(m, "学习结果图", "Training result image");
            Add(m, "训练当前图", "Train current image");
            Add(m, "训练新模式", "Train new model");
            Add(m, "训练总图数：", "Total training images:");
            Add(m, "阈值比例", "Threshold ratio");
            Add(m, "阈值偏移", "Threshold offset");
            Add(m, "运行差异图", "Run difference image");
            Add(m, "发送mes", "Send MES");
            Add(m, "反序列化", "Deserialize");
            Add(m, "序列化", "Serialize");
            Add(m, "发送时间:", "Send time:");
            Add(m, "开始", "Start");
            Add(m, "定时读取，曲线显示", "Timed reading, curve display");
            Add(m, "此处假定数据类型已经确定，为short:", "This assumes that the type of data is determined for short:");
            Add(m, "间隔必须为正整数！", "The interval must be a positive integer!");
            Add(m, "博客地址：", "Blogs:");
            Add(m, "使用协议：", "Protocols:");
            Add(m, "写操作已降级为逐地址写入", "Write degraded to per-address write");
            Add(m, "显示逻辑0", "Show logic 0");
            Add(m, "显示逻辑1", "Show logic 1");
            Add(m, "将要关闭参数设置页面，是否继续？", "The parameter settings page will be closed. Continue?");

            // ================= FormSaveImageConfig 存图设置 =================
            Add(m, "基本设置", "Basic settings");
            Add(m, "启用定制存图", "Enable custom image saving");
            Add(m, "根目录：", "Root folder:");
            Add(m, "浏览...", "Browse...");
            Add(m, "打开目录", "Open folder");
            Add(m, "日期格式：", "Date format:");
            Add(m, "例：yyyy-MM-dd（也可 yyyyMMdd，每天自动一个文件夹）", "Example: yyyy-MM-dd (or yyyyMMdd; one folder per day)");
            Add(m, "图片格式：", "Image format:");
            Add(m, "JPG 质量：", "JPG quality:");
            Add(m, "（50-100，仅 JPG 生效）", "(50-100, JPG only)");
            Add(m, "保存天数：", "Retention days:");
            Add(m, "天（0 = 不自动删除）", "days (0 = never delete)");
            Add(m, "每次启动软件清理更早的“日期”文件夹及其中的图片，仅启用定制存图时生效",
                "On each startup, delete older date folders and their images. Only effective when custom image saving is enabled.");
            Add(m, "相机配置", "Camera settings");
            Add(m, "勾选要存图的相机；存图目录填同一个名字 = 合并到同一文件夹",
                "Check the cameras to save; same folder name = merge into one folder");
            Add(m, "全部启用", "Enable all");
            Add(m, "全部停用", "Disable all");
            Add(m, "目录应用到全部", "Apply folder to all");
            Add(m, "启用", "Enabled");
            Add(m, "存图目录", "Save folder");
            Add(m, "存图名称（不含扩展名）", "File name (without extension)");
            Add(m, "产品编号来源", "Product code source");
            Add(m, "每产品张数", "Slots per product");
            Add(m, "根目录下的第一层目录，可留空；多台相机填同一个名字 = 合并到同一文件夹",
                "First-level folder under root; may be empty; same name = merge into one folder");
            Add(m, "支持 {相机} {序号} {日期} {时间} {文件夹}；留空自动用 相机N",
                "Supports {相机} {序号} {日期} {时间} {文件夹}; empty = Camera N");
            Add(m, "存图目录用的产品编码取哪个通讯通道的实时值；默认“跟随触发值”= 字符串触发用触发串、其余用 triggerZifu。通道未连接/读取失败/过期/为空时跳过本帧存图并记日志",
                "Which comm channel supplies the product code for the save folder; default \"Follow trigger value\" = string trigger uses trigger string, others use triggerZifu. If the channel is disconnected/failed/expired/empty, skip saving this frame and log it");
            Add(m, "同一相机在同一产品文件夹里的循环槽位数：内壁/外壁填 3，顶部/底部填 1",
                "Cyclic slot count for one camera in the same product folder: inner/outer wall 3, top/bottom 1");
            Add(m, "预览：", "Preview:");
            Add(m, "取消", "Cancel");
            Add(m, "关闭时完全不影响现有存图逻辑；开启后按本窗口的目录/名称存图",
                "When off, existing image saving is unaffected; when on, save using this window's folder/name settings");
            Add(m, "示例：E:\\fuNok", "Example: E:\\fuNok");
            Add(m, "日期文件夹格式，默认 yyyy-MM-dd", "Date folder format, default yyyy-MM-dd");
            Add(m, "保留天数：每次启动软件删除更早的“日期”文件夹及其图片；0 = 不自动删除",
                "Retention days: on startup delete older date folders and images; 0 = never delete");
            Add(m, "勾选启用；存图目录留空表示不增加这一层；每产品张数=同一相机的循环槽位数",
                "Check to enable; empty folder skips this level; slots = cyclic slot count of the camera");
            Add(m, "保存到 code.ini 并立即生效", "Save to code.ini and take effect immediately");
            Add(m, "跟随触发值", "Follow trigger value");
            Add(m, "跟随触发值（默认）", "Follow trigger value (default)");
            Add(m, "（当前通讯页未定义）", " (not defined in current comm page)");
            Add(m, "请先填写根目录", "Please enter the root folder first");
            Add(m, "请填写存图根目录。", "Please enter the image root folder.");
            Add(m, "根目录不存在，请先选择或创建。", "The root folder does not exist. Please select or create it first.");
            Add(m, "根目录要填完整路径，例如 E:\\fuNok。", "The root folder must be a full path, e.g. E:\\fuNok.");
            Add(m, "根目录不是合法路径，例如 E:\\fuNok。", "The root folder is not a valid path, e.g. E:\\fuNok.");
            Add(m, "根目录含有 Windows 不允许的字符，例如 E:\\fuNok。", "The root folder contains characters not allowed by Windows, e.g. E:\\fuNok.");
            Add(m, "根目录指向的是一个文件，请选择文件夹。", "The root folder points to a file. Please select a folder.");
            Add(m, "日期格式必须包含完整的年、月、日且不能含时间，例如 yyyy-MM-dd。\n不支持 yyyy-MM、yyyy 等月/年粒度，否则可能误删整月/整年目录。",
                "The date format must contain full year, month and day without time, e.g. yyyy-MM-dd.\nMonth/year-only formats like yyyy-MM or yyyy are not supported because they may delete a whole month/year folder.");
            Add(m, "日期格式不合法，例如：yyyy-MM-dd。", "Invalid date format, e.g. yyyy-MM-dd.");
            Add(m, "已勾选“启用定制存图”，但没有任何相机被启用。", "\"Enable custom image saving\" is checked, but no camera is enabled.");
            Add(m, "选择存图根目录（其下自动按 相机目录\\日期\\触发字符串 建子文件夹）",
                "Select the image root folder (subfolders are created as camera folder\\date\\trigger string)");

            // ================= 格式化模板（供 Lang.F / Lang.SetF 使用）=================
            Add(m, "{0}使用中", "{0} In use");
            Add(m, "{0}屏蔽中", "{0} Disabled");
            Add(m, "相机{0}", "Camera {0}");
            Add(m, "产品类型:相机{0}", "Product type: Camera {0}");
            Add(m, "相机{0} 待机", "Camera {0} standby");
            Add(m, "帧率 {0} fps", "FPS {0} fps");
            Add(m, "（采{0}）", " (acq {0})");
            Add(m, "切换流程{0}:", "Switching flow {0}:");
            Add(m, "切换方案{0}:", "Switching scheme {0}:");
            Add(m, "相机{0}标定成功", "Camera {0} calibrated successfully");
            Add(m, "端口号：{0}|", "Port: {0}|");
            Add(m, "波特率：{0}|", "Baud rate: {0}|");
            Add(m, "数据位：{0}|", "Data bits: {0}|");
            Add(m, "停止位：{0}|", "Stop bits: {0}|");
            Add(m, "校验:{0}", "Parity: {0}");
            Add(m, "校验：{0}", "Parity: {0}");
            Add(m, "（当前通讯页未定义 #{0}）", " (not defined in current comm page #{0})");
            Add(m, "把相机{0} 的存图目录“{1}”应用到全部 {2} 台相机？\n（留空表示不增加这一层）",
                "Apply camera {0}'s folder \"{1}\" to all {2} cameras?\n(Leave empty to skip this level)");
            Add(m, "相机{0} 的每产品张数必须是 1-{1} 的整数。",
                "Camera {0} slots per product must be an integer between 1 and {1}.");
            Add(m, "根目录所在磁盘/共享不存在：{0}", "Root drive/share does not exist: {0}");
            Add(m, "有效方案 {0} / 上限 {1} 行（双击路径列可选 vpp；编辑即时生效，保存写入配置）",
                "Valid schemes {0} / limit {1} rows (double-click the path column to pick a vpp; edits take effect immediately and are saved to config)");
            Add(m, "仓库标签：v{0}（git tag，随推送仓库发布）", "Repository tag: v{0} (git tag, published with the repo)");
            Add(m, "方案数已达上限 {0} 行。", "Scheme count has reached the limit of {0} rows.");
            Add(m, "反馈通道「{0}」已绑定到相机{1}，两相机绑同一通道会互相覆盖数据，请选择其它通道。",
                "Feedback channel \"{0}\" is already bound to camera {1}. Two cameras bound to the same channel will overwrite each other's data. Please choose another channel.");
            Add(m, "系统日期异常（{0}），请先校准系统时间后再解码。",
                "System date is abnormal ({0}). Calibrate the system time before activation.");
            Add(m, "该授权串已过期（到期日 {0}），请更换新的授权串。",
                "This activation code has expired (expiry date {0}). Please use a new activation code.");
            Add(m, "解码失败：无法写入授权文件。", "Activation failed: cannot write the license file.");
            Add(m, "解码失败：无法写入 code.ini。", "Activation failed: cannot write code.ini.");
            Add(m, "请以管理员身份运行软件后重试。", "Run the software as administrator and try again.");
            Add(m, "方案装载失败，本次切换已中止，相机任务已清空。", "Scheme mount failed. This switch was aborted and camera jobs were cleared.");
            Add(m, "请检查方案文件后重新切换。", "Check the scheme file and switch again.");
            Add(m, "检测线程未在限定时间内排空，本次未做强制释放。\n若稍后重新打开软件或相机提示「无权限(0x80000203)/设备被占用」，请等待约 10~30 秒后重试，必要时重启电脑。",
                "The inspection thread did not drain in time, so no forced release was performed.\nIf reopening the software or camera later reports \"Access denied (0x80000203) / device occupied\", wait about 10-30 seconds and try again, or restart the computer if necessary.");
            Add(m, "输入错误:", "Input error:");
            Add(m, "CCD相机1-1", "CCD Camera 1-1");
            Add(m, "CCD相机1-2", "CCD Camera 1-2");
            Add(m, "CCD相机1-3", "CCD Camera 1-3");
            Add(m, "CCD相机2-1", "CCD Camera 2-1");
            Add(m, "CCD相机2-2", "CCD Camera 2-2");
            Add(m, "CCD相机2-3", "CCD Camera 2-3");
            Add(m, "CCD相机3-1", "CCD Camera 3-1");
            Add(m, "CCD相机3-2", "CCD Camera 3-2");
            Add(m, "CCD相机3-3", "CCD Camera 3-3");
            Add(m, "端口号：端口未打开|", "Port: not open|");
            Add(m, "波特率：端口未打开|", "Baud rate: not open|");
            Add(m, "数据位：端口未打开|", "Data bits: not open|");
            Add(m, "停止位：端口未打开|", "Stop bits: not open|");
            Add(m, "校验: 端口未打开", "Parity: not open");
            Add(m, "预览失败：", "Preview failed: ");
            Add(m, "当前版本：v{0}", "Current version: v{0}");
            Add(m, "发布日期：{0}", "Release date: {0}");
            Add(m, "所属仓库：{0}", "Repository: {0}");
            Add(m, "程序生成时间：{0}", "Build time: {0}");
            Add(m, "接收数据在：{0}", "Received data saved to: {0}");
            Add(m, "相机{0}未打开，无法触发", "Camera {0} is not open, cannot trigger");
            Add(m, "相机{0}未开始采集，请先启动采集再触发", "Camera {0} is not acquiring. Start acquisition before triggering");
            Add(m, "相机{0}触发失败", "Camera {0} trigger failed");
            Add(m, "以下相机打开失败（0x80000203）：{0}", "The following cameras failed to open (0x80000203):{0}");

            return m;
        }
    }
}
