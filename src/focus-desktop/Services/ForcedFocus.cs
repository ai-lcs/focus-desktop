namespace focus_desktop.Services;

/// <summary>仅正式模式按下开始后限制退出，工作段结束时通知已打开的退出窗口。</summary>
public static class ForcedFocus
{
    /// <summary>当前是否处于强制专注（对退出验证生效）。</summary>
    public static bool Active { get; private set; }

    public static event Action? Changed;

    /// <summary>进入强制专注。预览/DEV 模式传入 enforce=false（仅演示 UI 态）。</summary>
    public static void Enable(bool enforce)
    {
        if (!enforce || Active) return;
        Active = true;
        Changed?.Invoke();
    }

    /// <summary>解除（番茄钟专注段完成自动触发；也是唯一正常出口）。</summary>
    public static void Release()
    {
        if (!Active) return;
        Active = false;
        Changed?.Invoke();
    }

    /// <summary>退出弹窗是否应禁用输入（预览模式演示态：显示提示但不禁用，方便用户随时退出预览）。</summary>
    public static bool BlocksExitInput(bool isPreview) => isPreview ? false : Active;
}
