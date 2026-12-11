using System;
using System.IO;
using System.Text;
using WindowsFormsApplication1;
using Xunit;

namespace VP8CamUnitTests;

/// <summary>
/// ch:v1.3.68 方案保存原子写回归：
///   钉住“保存失败绝不破坏原 .vpp、旧版滚动到 备份\*.bak、半成品临时文件必须清理、
///   临时文件不得被 *.vpp* 过滤器选中”。
/// </summary>
public class AtomicFileSaveTests : IDisposable
{
    private readonly string _dir;

    public AtomicFileSaveTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "AtomicFileSaveTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    private string P(string name) => Path.Combine(_dir, name);

    [Fact]
    public void FirstSave_TargetMissing_WritesDirectly_NoTempNoBackup()
    {
        string target = P("a.vpp");

        AtomicFileSave.Write(target, tmp => File.WriteAllText(tmp, "第一版", Encoding.UTF8));

        Assert.Equal("第一版", File.ReadAllText(target, Encoding.UTF8));
        Assert.False(File.Exists(AtomicFileSave.TempPathFor(target)), "成功后不应残留临时文件");
        Assert.False(File.Exists(AtomicFileSave.BackupPathFor(target)), "首次保存没有旧文件，不应产生 .bak");
    }

    [Fact]
    public void Overwrite_RollsOldContentToBackup_AndKeepsBackupOnSameVolume()
    {
        string target = P("a.vpp");
        File.WriteAllText(target, "旧方案", Encoding.UTF8);

        AtomicFileSave.Write(target, tmp => File.WriteAllText(tmp, "新方案", Encoding.UTF8));

        Assert.Equal("新方案", File.ReadAllText(target, Encoding.UTF8));
        Assert.Equal("旧方案", File.ReadAllText(AtomicFileSave.BackupPathFor(target), Encoding.UTF8));
        Assert.Equal(Path.Combine(_dir, "备份", "a.vpp.bak"), AtomicFileSave.BackupPathFor(target));
        Assert.False(File.Exists(target + ".bak"), "备份不得留在方案同目录");
        Assert.True(
            string.Equals(Path.GetPathRoot(target), Path.GetPathRoot(AtomicFileSave.BackupPathFor(target)),
                StringComparison.OrdinalIgnoreCase),
            "备份必须与方案同卷，否则 File.Replace 退化成非原子兜底");
        Assert.False(File.Exists(AtomicFileSave.TempPathFor(target)));
    }

    [Fact]
    public void WriteThrowsMidway_OriginalBytesUntouched_NoBackupNoTemp()
    {
        string target = P("a.vpp");
        byte[] before = Encoding.UTF8.GetBytes("完好的原方案");
        File.WriteAllBytes(target, before);

        Assert.Throws<InvalidOperationException>(() =>
            AtomicFileSave.Write(target, tmp =>
            {
                File.WriteAllText(tmp, "写了一半", Encoding.UTF8);
                throw new InvalidOperationException("模拟序列化中途失败");
            }));

        Assert.Equal(before, File.ReadAllBytes(target));
        Assert.False(File.Exists(AtomicFileSave.BackupPathFor(target)));
        Assert.False(File.Exists(AtomicFileSave.TempPathFor(target)));
    }

    [Fact]
    public void CallbackWritesNothing_AlsoFailsWithoutTouchingOriginal()
    {
        string target = P("a.vpp");
        byte[] before = Encoding.UTF8.GetBytes("原方案");
        File.WriteAllBytes(target, before);

        Assert.Throws<InvalidOperationException>(() =>
            AtomicFileSave.Write(target, tmp => throw new InvalidOperationException("打开临时文件即失败")));

        Assert.Equal(before, File.ReadAllBytes(target));
        Assert.False(File.Exists(AtomicFileSave.TempPathFor(target)));
    }

    [Fact]
    public void TargetDirectoryMissing_IsCreated()
    {
        string target = Path.Combine(_dir, "sub", "new", "a.vpp");

        AtomicFileSave.Write(target, tmp => File.WriteAllText(tmp, "x", Encoding.UTF8));

        Assert.True(File.Exists(target));
    }

    [Fact]
    public void ThreeSaves_BackupAlwaysHoldsPreviousVersion()
    {
        string target = P("a.vpp");
        AtomicFileSave.Write(target, tmp => File.WriteAllText(tmp, "v1", Encoding.UTF8));
        AtomicFileSave.Write(target, tmp => File.WriteAllText(tmp, "v2", Encoding.UTF8));
        AtomicFileSave.Write(target, tmp => File.WriteAllText(tmp, "v3", Encoding.UTF8));

        Assert.Equal("v3", File.ReadAllText(target, Encoding.UTF8));
        Assert.Equal("v2", File.ReadAllText(AtomicFileSave.BackupPathFor(target), Encoding.UTF8));
    }

    [Fact]
    public void TempPath_StripsVppSoOpenDialogFilterCannotPickIt()
    {
        string temp = AtomicFileSave.TempPathFor(P("方案.VPP"));

        Assert.Equal(P("方案.saving"), temp);
        Assert.False(temp.IndexOf(".vpp", StringComparison.OrdinalIgnoreCase) >= 0,
            "临时文件名不得包含 .vpp，否则打开对话框的 *.vpp* 过滤器会选中半成品");
    }

    [Fact]
    public void IsDeadImageException_WalksInnerExceptions()
    {
        var ex = new InvalidOperationException("外层包装",
            new Exception("再包一层", new ObjectDisposedException("CogImage8Grey")));

        Assert.True(AtomicFileSave.IsDeadImageException(ex));
        Assert.False(AtomicFileSave.IsDeadImageException(new InvalidOperationException("普通失败")));
    }

    [Fact]
    public void Write_RejectsNullArguments()
    {
        Assert.Throws<ArgumentNullException>(() => AtomicFileSave.Write(null, tmp => { }));
        Assert.Throws<ArgumentNullException>(() => AtomicFileSave.Write(P("a.vpp"), null));
    }
}
