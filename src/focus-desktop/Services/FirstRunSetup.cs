using System.IO;

namespace focus_desktop.Services;

/// <summary>
/// 首次运行 Setup 模式（spec §9）：
/// - 首次启动时先进入登录准备，不接管桌面
/// - 配置提交后仍处于登录引导态；点「开始专注」→ 写 setup_done → 立即进锁定
/// - setup_done 完成后每次启动：直接锁定
/// setup_done 独立于 config.json（config 可能被手改，setup_done 只关心"用过了没有"）
/// </summary>
public static class FirstRunSetup
{
    // 2.x 的首次设置记录不能代替用户首次确认进入 3.0 桌面。
    private static string SetupFile => Path.Combine(Paths.DataDir, "setup_done.v3.flag");

    public static bool IsSetupComplete() => File.Exists(SetupFile);

#if FULL_DESKTOP
    // A fresh configuration must not inherit a marker left by a removed config.
    internal static void ResetCompletion()
    {
        if (File.Exists(SetupFile)) File.Delete(SetupFile);
    }
#endif

    public static void EnterSetupMode()
    {
        // Setup 模式本质 = 一个标志位，App 层读它决定是否 Enter()
        // 标志文件在 CompleteSetup() 时写入
    }

    public static void CompleteSetup()
    {
        Paths.EnsureDirectories();
        AtomicFile.WriteAllText(SetupFile, DateTimeOffset.Now.ToString("O"));
    }
}
