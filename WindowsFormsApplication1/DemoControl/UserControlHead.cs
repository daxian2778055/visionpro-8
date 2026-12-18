using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Data;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace WindowsFormsApplication1.DemoControl
{
    public partial class UserControlHead : UserControl
    {
        public UserControlHead( )
        {
            InitializeComponent( );
        }

        private void LinkLabel1_LinkClicked( object sender, LinkLabelLinkClickedEventArgs e )
        {
            try
            {
                System.Diagnostics.Process.Start( linkLabel1.Text );
            }
            catch (Exception ex)
            {
                HslCommunication.BasicFramework.SoftBasic.ShowExceptionMessage( ex );
            }
        }

        private void UserControlHead_Load( object sender, EventArgs e )
        {
            // ch:v1.3.72 语言统一由 Lang 管理（不再按 Program.Language 写死中/英文，避免切换回中文无法还原）
            Lang.Set(label2, "博客地址：");
            Lang.Set(label4, "使用协议：");

            label20.Text = "Version: V" + HslCommunication.BasicFramework.SoftBasic.FrameworkVersion.ToString( );

            if (!Program.ShowAuthorInfomation)
            {
                label2.Visible = false;
                linkLabel1.Visible = false;
                label20.Visible = false;
            }
        }

        [Browsable(true)]
        [Category( "HslCommunicationDemo" )]
        [DefaultValue( "http://www.hslcommunication.cn" )]
        public string HelpLink
        {
            get => linkLabel1.Text;
            set
            {
                linkLabel1.Text = value;
            }
        }

        [Browsable( true )]
        [Category( "HslCommunicationDemo" )]
        [DefaultValue( "Hsl" )]
        public string ProtocolInfo
        {
            get => label5.Text;
            set
            {
                if (string.IsNullOrEmpty( value ))
                {
                    label4.Visible = false;
                }
                else
                {
                    label4.Visible = true;
                }
                label5.Text = value;
            }
        }
    }
}
