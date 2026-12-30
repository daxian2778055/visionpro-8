using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;

namespace WindowsFormsApplication1
{
    /// <summary>
    /// ch:v1.3.72 全局界面语言服务（WinForms 侧）：
    ///   - 词典查词/格式化：T/F；动态文案写控件用 Set/SetF（同时记录中文原文，切换回中文可还原）；
    ///   - 控件树递归本地化：Attach/Apply（Label/Button/CheckBox/GroupBox/TabPage/Form/菜单/表格表头等）；
    ///   - 逻辑值保真下拉框：ComboValue/SetComboValue（界面显示英文，读写配置/比较逻辑仍是中文原值）；
    ///   - 统一消息框：MsgBox（自动翻译文案与标题，未命中词典回退中文）；
    ///   - 语言切换事件：SetLanguage 后自动刷新所有已 Attach 的窗体（含已打开的子窗体），
    ///     新建窗体在构造/显示时 Attach 即按当前语言显示。
    ///   日志（MsgErroeLog）不在此翻译：保留中文原文便于现场检索与既有日志解析。
    /// </summary>
    public static class Lang
    {
        private sealed class TextHolder
        {
            public string Original;
            public string Translated;
        }

        private sealed class ComboBinding
        {
            public string[] LogicValues;
            public string[] Displays;
        }

        private sealed class CheckedListBinding
        {
            public string[] LogicValues;
            public string[] Displays;
        }

        private sealed class FontState
        {
            public Font OriginalFont;
        }

        private static readonly object Sync = new object();
        private static readonly ConditionalWeakTable<Control, FontState> FontStates = new ConditionalWeakTable<Control, FontState>();
        private static readonly Dictionary<string, Font> FittedFonts = new Dictionary<string, Font>();
        private static readonly object FontCacheSync = new object();
        private static readonly ConditionalWeakTable<object, TextHolder> TextHolders = new ConditionalWeakTable<object, TextHolder>();
        private static readonly ConditionalWeakTable<ComboBox, ComboBinding> ComboBindings = new ConditionalWeakTable<ComboBox, ComboBinding>();
        private static readonly ConditionalWeakTable<CheckedListBox, CheckedListBinding> CheckedListBindings = new ConditionalWeakTable<CheckedListBox, CheckedListBinding>();
        private static readonly ConditionalWeakTable<object, object> AttachedObjects = new ConditionalWeakTable<object, object>();
        private static readonly List<WeakReference> Roots = new List<WeakReference>();
        private static bool _english;

        public static bool IsEnglish
        {
            get { return _english; }
        }

        public static string CurrentCode
        {
            get { return _english ? "En" : "zh-CN"; }
        }

        public static event EventHandler LanguageChanged;

        /// <summary>是否中文语言码（空/zh 开头均视为中文）。</summary>
        public static bool IsChineseCode(string code)
        {
            if (string.IsNullOrEmpty(code)) return true;
            string c = code.Trim().ToLowerInvariant();
            return c.Length == 0 || c == "zh" || c.StartsWith("zh-", StringComparison.Ordinal);
        }

        /// <summary>程序启动时从 code.ini [ui] language 恢复语言；读取失败按中文启动，绝不阻塞启动。</summary>
        public static void InitFromIni(string iniPath)
        {
            string code = "zh-CN";
            try
            {
                if (!string.IsNullOrEmpty(iniPath) && System.IO.File.Exists(iniPath))
                {
                    demo.ClassIni ini = new demo.ClassIni();
                    ini.ReadINIFile(iniPath);
                    string saved = (ini.ReadString("ui", "language", "zh-CN") ?? "zh-CN").Replace("\0", "").Trim();
                    if (saved.Length > 0) code = saved;
                }
            }
            catch
            {
                code = "zh-CN";
            }
            SetLanguage(code);
        }

        /// <summary>
        /// 切换语言：更新线程文化（与旧 comboBox39 行为一致）、同步 Program.Language、刷新全部已挂接窗体并触发事件。
        ///   zh-CN → 中文；En（以及暂未完成的 Fr/Ja）→ 英文界面。
        /// </summary>
        public static void SetLanguage(string code)
        {
            bool english = !IsChineseCode(code);
            bool changed = _english != english;
            _english = english;
            try
            {
                CultureInfo culture = english ? new CultureInfo("en-US") : new CultureInfo("zh-CN");
                Thread.CurrentThread.CurrentUICulture = culture;
                Thread.CurrentThread.CurrentCulture = culture;
            }
            catch { }
            Program.Language = english ? 2 : 1;
            ApplyAllRoots();
            if (changed)
            {
                EventHandler handler = LanguageChanged;
                if (handler != null)
                {
                    try { handler(null, EventArgs.Empty); }
                    catch { }
                }
            }
        }

        /// <summary>精确查词；未命中返回中文原文。</summary>
        public static string T(string zh)
        {
            if (string.IsNullOrEmpty(zh)) return zh;
            if (!_english) return zh;
            string en = LanguageCatalog.Translate(zh);
            return en ?? zh;
        }

        /// <summary>按模板翻译并格式化（模板与译文需保持 {0} 占位符一致）。</summary>
        public static string F(string zhFormat, params object[] args)
        {
            if (string.IsNullOrEmpty(zhFormat)) return zhFormat;
            if (!_english) return SafeFormat(zhFormat, args);
            return LanguageCatalog.Format(zhFormat, args);
        }

        private static string SafeFormat(string format, object[] args)
        {
            if (args == null || args.Length == 0) return format;
            try { return string.Format(CultureInfo.CurrentCulture, format, args); }
            catch (FormatException) { return format; }
        }

        /// <summary>按当前语言给控件赋动态文案（中文原文会被记录，切换回中文时还原）。</summary>
        public static void Set(Control control, string zh)
        {
            if (control == null) return;
            string zhText = zh ?? "";
            string enText = LanguageCatalog.TranslateDynamic(zhText);
            SetCore(control, zhText, enText);
        }

        /// <summary>按当前语言给控件赋格式化动态文案。</summary>
        public static void SetF(Control control, string zhFormat, params object[] args)
        {
            if (control == null) return;
            string zhText = SafeFormat(zhFormat, args);
            string enText = LanguageCatalog.Format(zhFormat, args);
            SetCore(control, zhText, enText);
        }

        private static void SetCore(object target, string zhText, string enText)
        {
            Control control = target as Control;
            if (control == null) return;
            TextHolder holder;
            if (TextHolders.TryGetValue(control, out holder))
            {
                holder.Original = zhText;
                holder.Translated = enText;
            }
            else
            {
                TextHolders.Add(control, new TextHolder { Original = zhText, Translated = enText });
            }
            string next = _english ? enText : zhText;
            if (control.Text != next) control.Text = next;
            FitControlText(control);
        }

        /// <summary>控件当前文案是否等于中文原文或其中/英文译文（用于“显示/隐藏”“顶/底”等状态判断）。</summary>
        public static bool Is(Control control, string zh)
        {
            if (control == null) return false;
            string text = control.Text ?? "";
            if (text == zh) return true;
            return text == LanguageCatalog.TranslateDynamic(zh);
        }

        /// <summary>读取下拉框的逻辑值（配置/比较用中文原值，不受界面语言影响）。</summary>
        public static string ComboValue(ComboBox combo)
        {
            if (combo == null) return "";
            ComboBinding binding;
            if (ComboBindings.TryGetValue(combo, out binding))
            {
                int idx = combo.SelectedIndex;
                if (idx >= 0 && idx < binding.LogicValues.Length)
                    return binding.LogicValues[idx];
                string text = combo.Text ?? "";
                for (int i = 0; i < binding.Displays.Length; i++)
                {
                    if (binding.Displays[i] == text) return binding.LogicValues[i];
                }
                return text;
            }
            return combo.Text ?? "";
        }

        /// <summary>按逻辑值（中文原值或英文显示串）选中下拉项。</summary>
        public static void SetComboValue(ComboBox combo, string logicValue)
        {
            if (combo == null) return;
            logicValue = logicValue ?? "";
            ComboBinding binding;
            if (ComboBindings.TryGetValue(combo, out binding))
            {
                for (int i = 0; i < binding.LogicValues.Length; i++)
                {
                    if (string.Equals(binding.LogicValues[i], logicValue, StringComparison.Ordinal))
                    {
                        if (combo.SelectedIndex != i) combo.SelectedIndex = i;
                        return;
                    }
                }
                for (int i = 0; i < binding.Displays.Length; i++)
                {
                    if (string.Equals(binding.Displays[i], logicValue, StringComparison.Ordinal))
                    {
                        if (combo.SelectedIndex != i) combo.SelectedIndex = i;
                        return;
                    }
                }
                // 不在列表：保持旧 combo.Text = value 的可编辑行为（DropDown 样式）
                string display = _english ? (LanguageCatalog.Translate(logicValue) ?? logicValue) : logicValue;
                if (combo.SelectedIndex != -1) combo.SelectedIndex = -1;
                combo.Text = display;
                return;
            }
            combo.Text = logicValue;
        }

        /// <summary>挂接窗体/控件：立即本地化一次，并在 Load/Shown/新增子控件及语言切换时自动刷新。</summary>
        public static void Attach(Control root)
        {
            if (root == null) return;
            lock (Sync)
            {
                if (AttachedObjects.TryGetValue(root, out _)) return;
                AttachedObjects.Add(root, new object());
                Roots.Add(new WeakReference(root));
            }
            try
            {
                Form form = root as Form;
                if (form != null)
                {
                    form.Load += delegate { Apply(root); };
                    form.Shown += delegate { Apply(root); };
                }
                UserControl uc = root as UserControl;
                if (uc != null) uc.Load += delegate { Apply(root); };
                root.ControlAdded += delegate(object s, ControlEventArgs e) { if (e != null && e.Control != null) Apply(e.Control); };
            }
            catch { }
            Apply(root);
        }

        /// <summary>递归本地化控件树（仅改显示文本，不碰 TextBox/ComboBox 项值/列表项/表格单元格等逻辑数据）。</summary>
        public static void Apply(Control root)
        {
            if (root == null) return;
            try
            {
                if (root.InvokeRequired)
                {
                    root.BeginInvoke(new Action<Control>(Apply), root);
                    return;
                }
                ApplyCore(root, new HashSet<object>());
            }
            catch { }
        }

        private static void ApplyCore(Control control, HashSet<object> visited)
        {
            if (control == null || visited.Contains(control)) return;
            visited.Add(control);

            try
            {
                // 跳过 VisionPro/Cognex 第三方编辑器内部控件，避免误改其自带界面文本
                string ns = control.GetType().Namespace ?? "";
                if (ns.StartsWith("Cognex", StringComparison.Ordinal)) return;
                if (control is ComboBox)
                {
                    BindCombo((ComboBox)control);
                    return;
                }
                if (control is CheckedListBox)
                {
                    BindCheckedList((CheckedListBox)control);
                    return;
                }
                if (control is TextBoxBase || control is ListControl || control is UpDownBase
                    || control is ProgressBar || control is TrackBar || control is PictureBox
                    || control is WebBrowser || control is PropertyGrid || control is MaskedTextBox)
                {
                    return;
                }
                if (control is DataGridView)
                {
                    ApplyGridColumns((DataGridView)control);
                    return;
                }
                if (control is ListView)
                {
                    ApplyListViewColumns((ListView)control);
                    return;
                }
                if (control is ToolStrip)
                {
                    ApplyToolStripItems(((ToolStrip)control).Items);
                }
                if (control is TabControl)
                {
                    TabControl tc = (TabControl)control;
                    for (int i = 0; i < tc.TabPages.Count; i++)
                    {
                        TabPage page = tc.TabPages[i];
                        ApplyTextObject(page, page.Text, delegate(string t) { page.Text = t; });
                        ApplyCore(page, visited);
                    }
                }
                if (ShouldLocalizeText(control))
                {
                    ApplyTextObject(control, control.Text, delegate(string t) { control.Text = t; });
                    FitControlText(control);
                }
                if (control.ContextMenuStrip != null)
                {
                    ApplyToolStripItems(control.ContextMenuStrip.Items);
                }
                for (int i = 0; i < control.Controls.Count; i++)
                {
                    ApplyCore(control.Controls[i], visited);
                }
            }
            catch { }
        }

        private static bool ShouldLocalizeText(Control control)
        {
            return control is Form || control is Label || control is LinkLabel
                || control is ButtonBase || control is GroupBox || control is TabPage;
        }

        private static void ApplyTextObject(object target, string current, Action<string> setter)
        {
            if (target == null || string.IsNullOrEmpty(current)) return;
            TextHolder holder;
            if (_english)
            {
                string en = LanguageCatalog.Translate(current);
                if (en == null || en == current) return;
                if (TextHolders.TryGetValue(target, out holder))
                {
                    if (holder.Translated != current)
                    {
                        holder.Original = current;
                        holder.Translated = en;
                    }
                }
                else
                {
                    TextHolders.Add(target, new TextHolder { Original = current, Translated = en });
                }
                if (current != en) setter(en);
            }
            else
            {
                if (TextHolders.TryGetValue(target, out holder))
                {
                    if (current == holder.Translated || holder.Translated == null)
                    {
                        if (holder.Original != null && current != holder.Original)
                            setter(holder.Original);
                        holder.Translated = null;
                    }
                }
            }
        }

        /// <summary>
        /// ch:v1.3.74 英文文案普遍比中文长，自动按可用宽度收缩单个文本控件的字号，避免 AutoSize 标签/按钮/复选框
        /// 向右扩张压到相邻控件。原始字体缓存后按当前文案重新计算，中英文来回切换不会累积缩放；字号下限 6pt。
        /// 只处理 Label/LinkLabel/Button/CheckBox/RadioButton，不改布局坐标、不改 ComboBox/TextBox/GroupBox（避免子控件继承缩放）。
        /// </summary>
        private static void FitControlText(Control control)
        {
            if (control == null) return;
            if (!(control is Label || control is LinkLabel || control is ButtonBase)) return;
            if (control.Parent == null) return;
            if (control.InvokeRequired) return; // 后台线程只改文案，布局适配留给 UI 线程（语言切换/Apply 时统一执行）
            try
            {
                FontState state;
                if (!FontStates.TryGetValue(control, out state))
                {
                    state = new FontState { OriginalFont = control.Font };
                    FontStates.Add(control, state);
                }
                Font original = state.OriginalFont;
                if (original == null) return;
                if (!ReferenceEquals(control.Font, original))
                    control.Font = original;

                string text = control.Text ?? "";
                if (text.Length == 0) return;

                bool autoSize = control.AutoSize && (control is Label || control is LinkLabel || control is CheckBox || control is RadioButton);
                int available = GetAvailableTextWidth(control, autoSize);
                if (available <= 0) return;
                int padding = GetTextPadding(control, autoSize);
                int required = MeasureTextWidth(text, original) + padding;
                if (required <= available) return;

                const float minSize = 6f;
                float size = original.SizeInPoints;
                if (size <= minSize) return;
                float target = size * ((float)available / required);
                if (target > size) target = size;
                if (target < minSize) target = minSize;
                for (int attempt = 0; attempt < 16; attempt++)
                {
                    Font candidate = GetFittedFont(original, target);
                    if (MeasureTextWidth(text, candidate) + padding <= available || target <= minSize + 0.01f)
                    {
                        control.Font = candidate;
                        return;
                    }
                    target -= 0.5f;
                    if (target < minSize) target = minSize;
                }
                control.Font = GetFittedFont(original, minSize);
            }
            catch { }
        }

        private static int GetAvailableTextWidth(Control control, bool autoSize)
        {
            if (!autoSize)
            {
                int width = control.ClientSize.Width;
                if (control is CheckBox || control is RadioButton) width -= 18;
                else if (control is Button) width -= 8;
                else if (control is Label) width -= 2;
                return width;
            }
            Control parent = control.Parent;
            if (parent == null) return control.Width;
            int best = parent.ClientSize.Width - control.Left - 2;
            for (int i = 0; i < parent.Controls.Count; i++)
            {
                Control sibling = parent.Controls[i];
                if (sibling == null || sibling == control || !sibling.Visible) continue;
                // 图片框/面板可能是作为背景或容器存在，不作为文本挤压边界，避免误缩覆盖层标签
                if (sibling is PictureBox || sibling is Panel) continue;
                if (sibling.Left <= control.Left) continue;
                if (control.Top < sibling.Bottom && sibling.Top < control.Bottom)
                {
                    int gap = sibling.Left - control.Left - 2;
                    if (gap < best) best = gap;
                }
            }
            return best;
        }

        private static int GetTextPadding(Control control, bool autoSize)
        {
            if (control is CheckBox || control is RadioButton) return autoSize ? 18 : 4;
            if (control is Button) return 10;
            return 2;
        }

        private static int MeasureTextWidth(string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int max = 0;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                Size size = TextRenderer.MeasureText(lines[i], font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                if (size.Width > max) max = size.Width;
            }
            return max;
        }

        private static Font GetFittedFont(Font baseFont, float size)
        {
            string key = baseFont.FontFamily.Name + "|" + size.ToString("0.00", CultureInfo.InvariantCulture) + "|" + ((int)baseFont.Style) + "|" + baseFont.GdiCharSet;
            lock (FontCacheSync)
            {
                Font cached;
                if (FittedFonts.TryGetValue(key, out cached)) return cached;
                Font created;
                try { created = new Font(baseFont.FontFamily, size, baseFont.Style, GraphicsUnit.Point, baseFont.GdiCharSet); }
                catch { created = new Font(baseFont.FontFamily, size, baseFont.Style); }
                FittedFonts[key] = created;
                return created;
            }
        }

        private static void ApplyToolStripItems(ToolStripItemCollection items)
        {
            if (items == null) return;
            for (int i = 0; i < items.Count; i++)
            {
                ToolStripItem item = items[i];
                if (item == null) continue;
                ApplyTextObject(item, item.Text, delegate(string t) { item.Text = t; });
                if (!string.IsNullOrEmpty(item.ToolTipText))
                {
                    ApplyTextObject(item, item.ToolTipText, delegate(string t) { item.ToolTipText = t; });
                }
                ToolStripDropDownItem drop = item as ToolStripDropDownItem;
                if (drop != null) ApplyToolStripItems(drop.DropDownItems);
            }
        }

        private static void ApplyGridColumns(DataGridView grid)
        {
            if (grid == null) return;
            for (int i = 0; i < grid.Columns.Count; i++)
            {
                DataGridViewColumn col = grid.Columns[i];
                if (col == null) continue;
                ApplyTextObject(col, col.HeaderText, delegate(string t) { col.HeaderText = t; });
                if (!string.IsNullOrEmpty(col.ToolTipText))
                {
                    ApplyTextObject(col, col.ToolTipText, delegate(string t) { col.ToolTipText = t; });
                }
            }
            if (!AttachedObjects.TryGetValue(grid, out _))
            {
                AttachedObjects.Add(grid, new object());
                grid.ColumnAdded += delegate { ApplyGridColumns(grid); };
                grid.DataBindingComplete += delegate { ApplyGridColumns(grid); };
            }
        }

        private static void ApplyListViewColumns(ListView listView)
        {
            if (listView == null) return;
            for (int i = 0; i < listView.Columns.Count; i++)
            {
                ColumnHeader header = listView.Columns[i];
                if (header == null) continue;
                ApplyTextObject(header, header.Text, delegate(string t) { header.Text = t; });
            }
        }

        /// <summary>
        /// 仅对“值稳定且逻辑读写已改走 ComboValue/SetComboValue”的下拉框做显示翻译：
        ///   参数名/通道名/工具名等由配置或 VPP 动态填充的下拉框保持原样，避免把数据值翻译后破坏索引与保存。
        /// </summary>
        private static bool IsBindableCombo(ComboBox combo)
        {
            Form form = combo.FindForm();
            string formName = form == null ? "" : form.GetType().Name;
            string name = combo.Name ?? "";
            if (formName == "Form1")
            {
                switch (name)
                {
                    case "comboBox1":
                    case "comboBox4":
                    case "comboBox5":
                    case "comboBox8":
                    case "comboBox25":
                    case "comboBox28":
                    case "comboBox31":
                    case "comboBox34":
                    case "comboBox2":
                    case "comboBox3":
                    case "comboBox6":
                    case "comboBox21":
                    case "comboBox22":
                    case "cbOutputCountMode":
                        return true;
                }
                return false;
            }
            if (formName == "Form3") return name == "comboBox5";
            if (formName == "FormModbus" || formName == "FormModbusRtu" || formName == "FormOmron")
                return name == "comboBox2" || name == "cb2";
            if (formName == "FormModbusRtu" && name == "comboBox1") return true;
            if (formName == "Form5") return name == "comboBox1";
            if (formName == "FormMelsecSerial") return name == "comboBox1";
            return false;
        }

        private static void BindCombo(ComboBox combo)
        {
            if (combo == null) return;
            ComboBinding binding;
            if (ComboBindings.TryGetValue(combo, out binding)) return;
            if (!IsBindableCombo(combo)) return;
            if (combo.DataSource != null) return;
            int count = combo.Items.Count;
            if (count <= 0) return;
            string[] logic = new string[count];
            for (int i = 0; i < count; i++)
            {
                object item = combo.Items[i];
                if (!(item is string)) return;
                logic[i] = (string)item;
            }
            binding = new ComboBinding { LogicValues = logic, Displays = new string[count] };
            ComboBindings.Add(combo, binding);
            RefreshCombo(combo, binding);
        }

        private static void RefreshCombo(ComboBox combo, ComboBinding binding)
        {
            int selected = combo.SelectedIndex;
            try
            {
                for (int i = 0; i < binding.LogicValues.Length; i++)
                {
                    string display = _english
                        ? (LanguageCatalog.Translate(binding.LogicValues[i]) ?? binding.LogicValues[i])
                        : binding.LogicValues[i];
                    binding.Displays[i] = display;
                    if (i < combo.Items.Count && !object.Equals(combo.Items[i], display))
                        combo.Items[i] = display;
                }
            }
            catch { }
            try
            {
                if (selected >= 0 && selected < combo.Items.Count && combo.SelectedIndex != selected)
                    combo.SelectedIndex = selected;
            }
            catch { }
        }

        /// <summary>CheckedListBox 只翻译显示项（按索引保持勾选/选中状态），不改动业务取值方式。</summary>
        private static void BindCheckedList(CheckedListBox list)
        {
            if (list == null) return;
            CheckedListBinding binding;
            if (!CheckedListBindings.TryGetValue(list, out binding))
            {
                int count = list.Items.Count;
                if (count <= 0) return;
                string[] logic = new string[count];
                for (int i = 0; i < count; i++)
                    logic[i] = Convert.ToString(list.Items[i], CultureInfo.CurrentCulture) ?? "";
                binding = new CheckedListBinding { LogicValues = logic, Displays = new string[count] };
                CheckedListBindings.Add(list, binding);
            }
            RefreshCheckedList(list, binding);
        }

        private static void RefreshCheckedList(CheckedListBox list, CheckedListBinding binding)
        {
            bool[] checkedStates = new bool[binding.LogicValues.Length];
            try
            {
                for (int i = 0; i < checkedStates.Length && i < list.Items.Count; i++)
                    checkedStates[i] = list.GetItemChecked(i);
            }
            catch { }
            int selected = list.SelectedIndex;
            try
            {
                for (int i = 0; i < binding.LogicValues.Length && i < list.Items.Count; i++)
                {
                    string display = _english
                        ? (LanguageCatalog.Translate(binding.LogicValues[i]) ?? binding.LogicValues[i])
                        : binding.LogicValues[i];
                    binding.Displays[i] = display;
                    if (!object.Equals(list.Items[i], display))
                        list.Items[i] = display;
                }
                for (int i = 0; i < checkedStates.Length && i < list.Items.Count; i++)
                    if (list.GetItemChecked(i) != checkedStates[i]) list.SetItemChecked(i, checkedStates[i]);
                if (selected >= 0 && selected < list.Items.Count && list.SelectedIndex != selected)
                    list.SelectedIndex = selected;
            }
            catch { }
        }

        private static void ApplyAllRoots()
        {
            List<Control> live = new List<Control>();
            lock (Sync)
            {
                for (int i = Roots.Count - 1; i >= 0; i--)
                {
                    Control c = Roots[i].Target as Control;
                    if (c == null || c.IsDisposed)
                    {
                        Roots.RemoveAt(i);
                        continue;
                    }
                    live.Add(c);
                }
            }
            for (int i = 0; i < live.Count; i++) Apply(live[i]);
        }

        // ================= 统一消息框（自动翻译文案与标题）=================

        private static string TranslateMsg(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (!_english) return text;
            return LanguageCatalog.TranslateDynamic(text);
        }

        public static DialogResult MsgBox(string text)
        {
            return System.Windows.Forms.MessageBox.Show(TranslateMsg(text));
        }

        public static DialogResult MsgBox(string text, string caption)
        {
            return System.Windows.Forms.MessageBox.Show(TranslateMsg(text), TranslateMsg(caption));
        }

        public static DialogResult MsgBox(string text, string caption, MessageBoxButtons buttons)
        {
            return System.Windows.Forms.MessageBox.Show(TranslateMsg(text), TranslateMsg(caption), buttons);
        }

        public static DialogResult MsgBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return System.Windows.Forms.MessageBox.Show(TranslateMsg(text), TranslateMsg(caption), buttons, icon);
        }

        public static DialogResult MsgBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        {
            return System.Windows.Forms.MessageBox.Show(TranslateMsg(text), TranslateMsg(caption), buttons, icon, defaultButton);
        }

        public static DialogResult MsgBox(IWin32Window owner, string text)
        {
            return System.Windows.Forms.MessageBox.Show(owner, TranslateMsg(text));
        }

        public static DialogResult MsgBox(IWin32Window owner, string text, string caption)
        {
            return System.Windows.Forms.MessageBox.Show(owner, TranslateMsg(text), TranslateMsg(caption));
        }

        public static DialogResult MsgBox(IWin32Window owner, string text, string caption, MessageBoxButtons buttons)
        {
            return System.Windows.Forms.MessageBox.Show(owner, TranslateMsg(text), TranslateMsg(caption), buttons);
        }

        public static DialogResult MsgBox(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            return System.Windows.Forms.MessageBox.Show(owner, TranslateMsg(text), TranslateMsg(caption), buttons, icon);
        }

        public static DialogResult MsgBox(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        {
            return System.Windows.Forms.MessageBox.Show(owner, TranslateMsg(text), TranslateMsg(caption), buttons, icon, defaultButton);
        }

        public static DialogResult MsgBox(IWin32Window owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton, MessageBoxOptions options)
        {
            return System.Windows.Forms.MessageBox.Show(owner, TranslateMsg(text), TranslateMsg(caption), buttons, icon, defaultButton, options);
        }
    }
}
