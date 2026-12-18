using Cognex.VisionPro;
using Cognex.VisionPro.Display;
using Cognex.VisionPro.PatInspect;
using Cognex.VisionPro.ToolBlock;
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
    public partial class Form9 : Form
    {
        CogToolBlock block4;
        public CogPatInspectTool Inspect1;
        public ICogRecord input_tu;
        public ICogRecord trian_tu;
        string tishi;
        private int max1;
        private int max2;
        public Form9(CogToolBlock block_44)
        {
            block4 = block_44;
            InitializeComponent();
            Lang.Attach(this); // ch:v1.3.72 挂接全局语言（窗体/控件/菜单随语言切换）
            InitRecordRenderer();
   
            //绑定ToolBlock事件
           // cogToolBlockEdit1.Subject.Ran += new EventHandler(GetResult1_VisionPro);
        }
        //cogToolBlockEdit1绑定事件
 
        private void Form9_Load(object sender, EventArgs e)
        {
            tishi = "";
            max1 = 0;
            max2 = 0;
        }

        private void Form9_FormClosing(object sender, FormClosingEventArgs e)
        {
            
        }

        private void button5_Click(object sender, EventArgs e)
        {
            try
            {
                Inspect1.Pattern.Train();
                tishi = "训练新模式成功";
            }
            catch
            {
                tishi = "训练新模式失败";
            }


            ShowRecord(pictureBoxInput, Inspect1.CreateCurrentRecord().SubRecords[2]);
        }

        private void button1_Click(object sender, EventArgs e)
        {
            try
            {
                CogImage8Grey image8 = Inspect1.InputImage;
                CogTransform2DLinear pose8 = Inspect1.Pose;
                Inspect1.Pattern.StatisticalTrain(image8, pose8);
                tishi = "训练成功";
            }
            catch
            {
                tishi = "训练失败";
            }


            ShowRecord(pictureBoxInput, Inspect1.CreateCurrentRecord().SubRecords[2]);
        }
        Dictionary<string, ICogTool> tools1 = new Dictionary<string, ICogTool>();
        Dictionary<string, string> toolName1 = new Dictionary<string, string>();
        public CogToolBlock block_11;
        private void comboBox27_DropDown(object sender, EventArgs e)
        {
            combdrop(comboBox27, block4, tools1);
        }
        private void combdrop(ComboBox combox, CogToolBlock blk, Dictionary<string, ICogTool> dic)
        {
            combox.Items.Clear();
            toolName1.Clear();
            dic.Clear();
            block_11 = null;
            int i = 0;
            int j = 0;
            int k = 0;
            foreach (ICogTool tool in blk.Tools)
            {
                if (!(tool is CogToolBlock) && (tool is CogPatInspectTool))
                {
                    dic.Add(tool.Name, tool);
                    combox.Items.Add(dic.Keys.Last());
                }
                if (tool is CogToolBlock)
                {
                    i++;
                    block_11 = tool as CogToolBlock;
                    //  j = 0;
                    foreach (ICogTool tool1 in block_11.Tools)
                    {
                        if (!(tool1 is CogToolBlock) && tool1 is CogPatInspectTool)
                        {
                            dic.Add("工具块" + i + "-" + tool1.Name, tool1);
                            combox.Items.Add(dic.Keys.Last());
                        }
                        if (tool1 is CogToolBlock)
                        {
                            j++;
                            block_11 = tool1 as CogToolBlock;
                            // k = 0;
                            foreach (ICogTool tool2 in block_11.Tools)
                            {
                                if (!(tool2 is CogToolBlock) && tool2 is CogPatInspectTool)
                                {
                                    dic.Add("工具块" + i + "-" + "工具块" + j + "-" + tool2.Name, tool2);
                                    combox.Items.Add(dic.Keys.Last());
                                }
                                if (tool2 is CogToolBlock)
                                {
                                    k++;
                                    block_11 = tool2 as CogToolBlock;
                                    foreach (ICogTool tool12 in block_11.Tools)
                                    {
                                        if (tool12 is CogPatInspectTool)
                                        {
                                            dic.Add("工具块" + i + "-" + "工具块" + j + "-" + "工具块" + k + "-" + tool12.Name, tool12);
                                            combox.Items.Add(dic.Keys.Last());
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        private void comboBox27_SelectedIndexChanged(object sender, EventArgs e)
        {
            bian = 1;
            Inspect1 = tools1[comboBox27.Text] as CogPatInspectTool;
            numericUpDown1.Value = (decimal)Inspect1.Pattern.ThresholdScale;
            numericUpDown2.Value = (decimal)Inspect1.Pattern.ThresholdOffset;
        }

        private void button2_Click(object sender, EventArgs e)
        {
            try
            {
                // ch:v1.3.68 模板保存同样走原子写：序列化失败不得破坏原有模板
                string templatePath = Application.StartupPath + "//模板//" + textBox2.Text + ".vpp";
                AtomicFileSave.Write(templatePath, tmp => CogSerializer.SaveObjectToFile(Inspect1, tmp));
                tishi = "保存模板成功";
            }
            catch (Exception ex)
            {
                tishi = (ex is AtomicFileSave.IntegrityLostException)
                    ? "保存模板失败(需按 .bak 恢复):" + ex.Message
                    : "保存模板失败:" + ex.Message;
            }
        }
        int bian = 0;
        int bian_1 = 0;
        private void button3_Click(object sender, EventArgs e)
        {
            try
            {
                bian = 1;
                Inspect1 = CogSerializer.LoadObjectFromFile(Application.StartupPath + "//模板//" + textBox2.Text + ".vpp") as CogPatInspectTool;
                numericUpDown1.Value = (decimal)Inspect1.Pattern.ThresholdScale;
                numericUpDown2.Value = (decimal)Inspect1.Pattern.ThresholdOffset;
                tools1[comboBox27.Text] = Inspect1;
                tishi = "加载模板成功";
            }
            catch
            {
                tishi = "加载模板失败";
            }
        }

        private void numericUpDown1_ValueChanged(object sender, EventArgs e)
        {
            if(bian==0)
            Inspect1.Pattern.ThresholdScale = (double)numericUpDown1.Value;
        }

        private void numericUpDown2_ValueChanged(object sender, EventArgs e)
        {
            if (bian == 0)
                Inspect1.Pattern.ThresholdOffset = (double)numericUpDown2.Value;
        }
        private bool front = false;
        private void timer1_Tick(object sender, EventArgs e)
        {
            if(bian==1&&bian_1==0)
            {
                bian_1 = 1;
            }
            else if(bian == 1 && bian_1 == 1)
            {
                bian_1 = 0;
                bian = 0;
            }
            if (this.Visible == true && front == false)
            {
                front = true;
                this.BringToFront();
                this.TopMost = true;
            }
            if (this.Visible == false)
            {
                front = false;
            }
        }

        private void timer2_Tick(object sender, EventArgs e)
        {
            Lang.Set(label3, tishi);
            if (Inspect1 != null)
            {
                numericUpDown1.Enabled = true;
                numericUpDown2.Enabled = true;
                label8.Text = Inspect1.Pattern.TrainedCount.ToString();
            }
            else
            {
                numericUpDown1.Enabled = false;
                numericUpDown2.Enabled = false;
            }
            if (input_tu != null)
            {
                ShowRecord(pictureBoxInput, input_tu);
                input_tu = null;
            }
            if (trian_tu != null)
            {
                ShowRecord(pictureBoxTrain, trian_tu);
                trian_tu = null;
            }
        }

        private CogRecordDisplay _recordRenderer;

        private void InitRecordRenderer()
        {
            if (_recordRenderer != null)
                return;
            _recordRenderer = new CogRecordDisplay();
            _recordRenderer.Visible = false;
            _recordRenderer.Size = new Size(64, 64);
            this.Controls.Add(_recordRenderer);
        }

        private void ShowRecord(PictureBox box, ICogRecord rec)
        {
            if (box == null || rec == null)
                return;
            InitRecordRenderer();
            if (_recordRenderer.IsHandleCreated == false)
                _recordRenderer.CreateControl();
            int w = box.Width > 8 ? box.Width : 266;
            int h = box.Height > 8 ? box.Height : 340;
            _recordRenderer.Width = w;
            _recordRenderer.Height = h;
            _recordRenderer.DrawingEnabled = false;
            _recordRenderer.Record = rec;
            _recordRenderer.BackColor = Color.FromArgb(255, 60, 60, 60);
            _recordRenderer.DrawingEnabled = true;
            _recordRenderer.Fit(true);
            Image src = null;
            try
            {
                src = _recordRenderer.CreateContentBitmap(CogDisplayContentBitmapConstants.Display, null, 0);
                Bitmap copy = new Bitmap(src);
                Image old = box.Image;
                box.Image = copy;
                if (old != null)
                {
                    try { old.Dispose(); } catch (Exception ex) { new ErrorLog().WriteLog(ex.ToString()); }
                }
            }
            catch
            {
                ICogImage img = rec.Content as ICogImage;
                if (img == null)
                    return;
                Bitmap raw = img.ToBitmap();
                Bitmap copy = new Bitmap(raw);
                raw.Dispose();
                Image old = box.Image;
                box.Image = copy;
                if (old != null)
                {
                    try { old.Dispose(); } catch (Exception ex) { new ErrorLog().WriteLog(ex.ToString()); }
                }
            }
            finally
            {
                try { _recordRenderer.Record = null; } catch (Exception ex) { new ErrorLog().WriteLog(ex.ToString()); }
                if (src != null)
                {
                    try { src.Dispose(); } catch (Exception ex) { new ErrorLog().WriteLog(ex.ToString()); }
                }
            }
        }
    }
}
