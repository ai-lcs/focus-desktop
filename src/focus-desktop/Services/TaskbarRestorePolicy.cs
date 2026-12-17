namespace focus_desktop.Services;

/// <summary>Bounded taskbar retry policy. The supplied callback performs one show-and-verify attempt.</summary>
public static class TaskbarRestorePolicy
{
    internal static bool IsOnScreen(int left, int top, int right, int bottom, int sw, int sh)
    {
        if (sw <= 0 || sh <= 0) return false;
        // 自动隐藏时可能只剩一道边缘。只统计主屏内实际可见的部分。
        var width = Math.Min(right, sw) - Math.Max(left, 0);
        var height = Math.Min(bottom, sh) - Math.Max(top, 0);
        if (width <= 0 || height <= 0) return false;
        return (width > sw / 2 && (bottom >= sh - 4 || top <= 4))
            || (height > sh / 2 && (left <= 4 || right >= sw - 4));
    }

    public static bool TryRestore(Func<int, bool> showAndVerify)
    {
        ArgumentNullException.ThrowIfNull(showAndVerify);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (showAndVerify(attempt)) return true;
        }

        return false;
    }
}
