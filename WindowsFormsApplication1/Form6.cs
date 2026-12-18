using Cognex.VisionPro.ToolBlock;
using Cognex.VisionPro.PMAlign;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WindowsFormsApplication1
{
    public partial class Form6 : Form
    {
        ErrorLog MsgErroeLog = new ErrorLog(); // ch:R10-8 与 Form8 对齐，异常不再裸奔
        CogToolBlock block1;
        private readonly int _cameraNo;
        private readonly object _blockGate;
        private object _lastSelectedPmTool;
        private string _lastSelectedFingerprint;
        private int _selectionScanTicks;
        private bool _selectionScanRunning;
        private int _lastScanErrorLogMs;
        public Form6(CogToolBlock block_11)
            : this(block_11, 0, null)
        {
        }

        public Form6(CogToolBlock block_11, int cameraNo, object blockGate)
        {
            block1 = block_11;
            _cameraNo = cameraNo;
            _blockGate = blockGate;
            InitializeComponent();
            Lang.Attach(this); // ch:v1.3.72 挂接全局语言（窗体/控件/菜单随语言切换）
            cogToolBlockEdit1.Subject = block1;
            //绑定ToolBlock事件
           // cogToolBlockEdit1.Subject.Ran += new EventHandler(GetResult1_VisionPro);
        }
        //cogToolBlockEdit1绑定事件
        public void GetResult1_VisionPro(object sender, EventArgs e)
        {
            // ch:R10-8 补 try；行尾 "\n" 说明本意逐条多行显示，原循环内赋值只剩最后一条；Value 改 ToString 取串，避免非 string 强转抛异常
            try
            {
                //获取ToolBlock中输出参数内容
                int OutPutElementsCount = cogToolBlockEdit1.Subject.Outputs.Count;
                string[] OutPutElements = cogToolBlockEdit1.Subject.Outputs.GetFormattedTerminalStrings();
                this.Result_label.Text = "";
                for (int i = 0; i < cogToolBlockEdit1.Subject.Outputs.Count; i++)
                {

                    int StartPosition = OutPutElements[i].IndexOf('|');
                    int EndPosition = OutPutElements[i].LastIndexOf('|');
                    string OutPutElementsName = OutPutElements[i].Substring(StartPosition + 1, EndPosition - StartPosition - 1);
                    object v = cogToolBlockEdit1.Subject.Outputs[OutPutElementsName].Value;
                    string OutPutElementsValue = v == null ? "" : v.ToString();
                    this.Result_label.Text += OutPutElementsName + ":" + OutPutElementsValue + "\n";

                }
            }
            catch (Exception ex)
            {
                MsgErroeLog.WriteLog(ex.Message + "_窗口1");
            };

        }
        private void Form6_Load(object sender, EventArgs e)
        {

        }

        private void Form6_FormClosing(object sender, FormClosingEventArgs e)
        {
            cogToolBlockEdit1.Subject = null;
        }
        private bool front = false;
        private void timer1_Tick(object sender, EventArgs e)
        {
            if (this.Visible == true && front == false)
            {
                front = true;
                this.BringToFront();
                //this.TopMost = true;
            }
            if (this.Visible == false)
            {
                front = false;
            }

            // ch:v1.3.69 原生 CogToolBlockEditV2 不暴露树节点选中事件；低频扫描内部编辑页，
            //   仅在 PMAlign/多模板 Subject 变化时记录“客户当前打开的是哪个工具”，避免全量日志无法定位。
            if (!_selectionScanRunning)
            {
                _selectionScanRunning = true;
                _selectionScanTicks++;
                try { ScanSelectedPmTool(this, _selectionScanTicks % 10 == 0); }
                catch (Exception ex)
                {
                    // ch:v1.3.69 扫描异常限频，避免每200ms刷日志
                    int now = Environment.TickCount;
                    if (unchecked(now - _lastScanErrorLogMs) >= 5000)
                    {
                        _lastScanErrorLogMs = now;
                        MsgErroeLog.WriteLog("【模板取证】选中工具扫描异常:" + ex.Message);
                    }
                }
                finally { _selectionScanRunning = false; }
            }
        }

        private void ScanSelectedPmTool(Control parent, bool forceFingerprint)
        {
            if (parent == null || !parent.Visible) return;
            foreach (Control child in parent.Controls)
            {
                if (!child.Visible) continue;
                CogPMAlignEditV2 singleEdit = child as CogPMAlignEditV2;
                if (singleEdit != null && singleEdit.Subject != null)
                {
                    ReportSelectedTool(singleEdit.Subject, forceFingerprint);
                    return;
                }
                CogPMAlignMultiEditV2 multiEdit = child as CogPMAlignMultiEditV2;
                if (multiEdit != null && multiEdit.Subject != null)
                {
                    ReportSelectedTool(multiEdit.Subject, forceFingerprint);
                    return;
                }
                ScanSelectedPmTool(child, forceFingerprint);
            }
        }

        private void ReportSelectedTool(object tool, bool forceFingerprint)
        {
            bool toolChanged = !ReferenceEquals(tool, _lastSelectedPmTool);
            if (!toolChanged && !forceFingerprint)
                return;

            bool lockTaken = false;
            string path = null;
            string fingerprint = null;
            try
            {
                if (_blockGate != null)
                {
                    // ch:v1.3.69 非阻塞取锁：检测线程正在 block.Run 时本拍直接跳过，不卡 UI
                    System.Threading.Monitor.TryEnter(_blockGate, 0, ref lockTaken);
                    if (!lockTaken)
                        return;
                }
                fingerprint = TemplateDiagnostics.DescribeSelectedTool(block1, tool, out path);
                if (fingerprint != null && fingerprint.StartsWith("读取选中工具异常", StringComparison.Ordinal))
                {
                    int nowErr = Environment.TickCount;
                    if (unchecked(nowErr - _lastScanErrorLogMs) >= 5000)
                    {
                        _lastScanErrorLogMs = nowErr;
                        MsgErroeLog.WriteLog("【模板取证】当前打开工具读取异常 camera=" + _cameraNo
                            + " path=\"" + (path ?? "<未匹配>") + "\" " + fingerprint);
                    }
                    return;
                }
                if (!toolChanged && string.Equals(fingerprint, _lastSelectedFingerprint, StringComparison.Ordinal))
                    return;
                _lastSelectedPmTool = tool;
                _lastSelectedFingerprint = fingerprint;
            }
            catch (Exception ex)
            {
                int nowErr = Environment.TickCount;
                if (unchecked(nowErr - _lastScanErrorLogMs) >= 5000)
                {
                    _lastScanErrorLogMs = nowErr;
                    MsgErroeLog.WriteLog("【模板取证】当前打开工具快照异常 camera=" + _cameraNo + ":" + ex.Message);
                }
                return;
            }
            finally
            {
                if (lockTaken) System.Threading.Monitor.Exit(_blockGate);
            }

            // ch:v1.3.69 截图/写盘移到锁外，避免持有 blockLock 时做 GDI 拷贝与 PNG 编码阻塞检测
            string screenshot = toolChanged
                ? TemplateDiagnostics.CaptureEditorWindow(this, _cameraNo, path)
                : "定时复查不重复截图";
            MsgErroeLog.WriteLog("【模板取证】当前打开工具 camera=" + _cameraNo
                + " path=\"" + (path ?? "<未匹配>") + "\" " + screenshot
                + "\r\n" + fingerprint);
        }
    }
}
