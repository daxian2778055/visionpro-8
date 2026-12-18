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
    public partial class Form10 : Form
    {
        CogToolBlock block3;
        public Form10(CogToolBlock block_33)
        {
            block3 = block_33;
            InitializeComponent();
            Lang.Attach(this); // ch:v1.3.72 挂接全局语言（窗体/控件/菜单随语言切换）
            cogToolBlockEdit1.Subject = block3;
        }

        private void Form10_Load(object sender, EventArgs e)
        {

        }

        private void Form10_FormClosing(object sender, FormClosingEventArgs e)
        {
            cogToolBlockEdit1.Subject = null;
        }
    }
}
