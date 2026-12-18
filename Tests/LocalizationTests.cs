using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WindowsFormsApplication1;
using Xunit;

namespace UnitTests
{
    /// <summary>
    /// ch:v1.3.72 中英文本地化词典回归：词典完整性、精确/动态翻译、换行归一化、模板占位符一致性。
    /// </summary>
    public class LocalizationTests
    {
        [Fact]
        public void Catalog_HasExpectedScale()
        {
            Assert.True(LanguageCatalog.Count > 400, "词典条目过少: " + LanguageCatalog.Count);
        }

        [Fact]
        public void Catalog_NoDuplicateOrEmptyValues_AndPlaceholdersMatch()
        {
            foreach (KeyValuePair<string, string> kv in LanguageCatalog.GetEntries())
            {
                Assert.False(string.IsNullOrWhiteSpace(kv.Key));
                Assert.False(string.IsNullOrWhiteSpace(kv.Value));
                Assert.NotEqual(kv.Key, kv.Value);
                HashSet<string> keySlots = ExtractSlots(kv.Key);
                HashSet<string> valueSlots = ExtractSlots(kv.Value);
                Assert.True(keySlots.SetEquals(valueSlots),
                    "占位符不一致 key=[" + kv.Key + "] value=[" + kv.Value + "]");
            }
        }

        private static HashSet<string> ExtractSlots(string text)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(text ?? "", @"\{(\d+)\}"))
                set.Add(m.Groups[1].Value);
            return set;
        }

        [Fact]
        public void Translate_Exact_And_UnknownFallback()
        {
            Assert.Equal("Save", LanguageCatalog.Translate("保存"));
            Assert.Equal("Camera 1:", LanguageCatalog.Translate("相机1："));
            Assert.Equal("Save image settings", LanguageCatalog.Translate("存图设置"));
            Assert.Null(LanguageCatalog.Translate("这是一句不存在的文案"));
            Assert.Null(LanguageCatalog.Translate(null));
            Assert.Null(LanguageCatalog.Translate(""));
        }

        [Fact]
        public void Translate_NormalizesCrLf()
        {
            string zh = "检测线程未在限定时间内排空，本次未做强制释放。\r\n若稍后重新打开软件或相机提示「无权限(0x80000203)/设备被占用」，请等待约 10~30 秒后重试，必要时重启电脑。";
            string en = LanguageCatalog.Translate(zh);
            Assert.NotNull(en);
            Assert.Contains("inspection thread did not drain", en);
        }

        [Theory]
        [InlineData("3使用中", "3 In use")]
        [InlineData("8屏蔽中", "8 Disabled")]
        [InlineData("相机2 待机", "Camera 2 standby")]
        [InlineData("帧率 25 fps", "FPS 25 fps")]
        [InlineData("帧率 25 fps（采30）", "FPS 25 fps (acq 30)")]
        [InlineData("产品类型:相机4", "Product type: Camera 4")]
        [InlineData("端口号：COM3|", "Port: COM3|")]
        [InlineData("切换流程2:abc", "Switching flow 2:abc")]
        [InlineData("相机3标定成功", "Camera 3 calibrated successfully")]
        [InlineData("CCD相机2-3", "CCD Camera 2-3")]
        [InlineData("相机5未打开，无法触发", "Camera 5 is not open, cannot trigger")]
        public void TranslateDynamic_Rules(string zh, string expected)
        {
            Assert.Equal(expected, LanguageCatalog.TranslateDynamic(zh));
        }

        [Fact]
        public void TranslateDynamic_UnknownReturnsOriginal()
        {
            const string raw = "未知动态文案 123";
            Assert.Equal(raw, LanguageCatalog.TranslateDynamic(raw));
        }

        [Fact]
        public void TranslateDynamic_MultiLineCameraOffline_AndMonitor()
        {
            Assert.Equal("0x1Camera 1 offline", LanguageCatalog.TranslateDynamic("0x1相机1断线"));
            Assert.Equal("Camera 2 offline", LanguageCatalog.TranslateDynamic("相机2断线"));
            Assert.Equal("0x1Camera 1 offline\nCamera 2 offline",
                LanguageCatalog.TranslateDynamic("0x1相机1断线\r\n相机2断线"));
            Assert.Equal("Error: port busy", LanguageCatalog.TranslateDynamic("错误：port busy"));
            Assert.Equal("TCP client connection failed", LanguageCatalog.TranslateDynamic("Tcpclient连接失败"));
        }

        [Fact]
        public void TranslateDynamic_ImageConflictMessage()
        {
            string zh = "相机2 与前面某台相机会写出同一个文件：E:\\out\\a.jpg\r\n"
                + "两台相机会互相覆盖，请改掉其中一台的存图目录或存图名称。\r\n"
                + "（\\ / : * ? \" < > | 等非法字符存图时会替换成 _）";
            string en = LanguageCatalog.TranslateDynamic(zh);
            Assert.StartsWith("Camera 2 would write the same file", en);
            Assert.Contains("overwrite each other", en);
        }

        [Fact]
        public void Format_Templates()
        {
            Assert.Equal("Camera 2", LanguageCatalog.Format("相机{0}", 2));
            Assert.Equal("5 In use", LanguageCatalog.Format("{0}使用中", 5));
            Assert.Equal("Switching flow 3:", LanguageCatalog.Format("切换流程{0}:", 3));
            Assert.Equal("Apply camera 1's folder \"A\" to all 8 cameras?\n(Leave empty to skip this level)",
                LanguageCatalog.Format("把相机{0} 的存图目录“{1}”应用到全部 {2} 台相机？\r\n（留空表示不增加这一层）", 1, "A", 8));
            Assert.Equal("Camera 4 slots per product must be an integer between 1 and 6.",
                LanguageCatalog.Format("相机{0} 的每产品张数必须是 1-{1} 的整数。", 4, 6));
        }
    }
}
