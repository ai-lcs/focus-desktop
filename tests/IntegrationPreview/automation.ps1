# Verify the accessible timer action inside an isolated, local integration preview.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$dir = (Resolve-Path -LiteralPath $Folder).Path
if (!(Test-Path -LiteralPath "$dir\visible-test.flag")) { throw 'Use a marked test folder' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class PreviewRenderer {
    delegate bool ChildCallback(IntPtr h, IntPtr param);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr hwnd, ChildCallback callback, IntPtr param);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder name, int count);
    public static IntPtr[] GetChildren(IntPtr parent) {
        var list = new List<IntPtr>();
        EnumChildWindows(parent, (hwnd, param) => {
            var name = new StringBuilder(128);
            GetClassName(hwnd, name, name.Capacity);
            if (name.ToString() == "Chrome_RenderWidgetHostHWND") list.Add(hwnd);
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
}
"@
$condition = [System.Windows.Automation.PropertyCondition]::new(
    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'playFree')
$process = Start-Process -FilePath "$dir\focus-desktop.exe" -WorkingDirectory $dir -PassThru -WindowStyle Hidden
try {
    $button = $null
    $watch = [Diagnostics.Stopwatch]::StartNew()
    while (!$button -and $watch.Elapsed.TotalSeconds -lt 15) {
        Start-Sleep -Milliseconds 100
        $process.Refresh()
        if ($process.HasExited) { throw 'Preview exited before interaction' }
        $window = $process.MainWindowHandle
        if ($window -eq 0) { continue }
        if ($process.MainWindowTitle -notmatch '集成预览') { throw 'Unexpected window' }
        # WPF can omit the hosted document. Query only this preview's renderer windows.
        foreach ($child in [PreviewRenderer]::GetChildren($window)) {
            try {
                $root = [System.Windows.Automation.AutomationElement]::FromHandle($child)
                $button = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
                if ($button) { break }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] {}
        }
    }
    if (!$button -or $button.Current.Name -notmatch '开始') { throw 'Timer not found' }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 100
        if ($button.Current.Name -match '暂停') { break }
    }
    if ($button.Current.Name -notmatch '暂停') { throw 'No timer feedback' }
    'PASS WebView2 UI Automation start and pause feedback'
}
finally {
    [void]$process.CloseMainWindow()
    if (!$process.WaitForExit(7000) -or $process.ExitCode -ne 0) { throw 'Preview did not exit cleanly' }
}
