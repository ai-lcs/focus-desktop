using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using focus_desktop.Services;
using DrawingIcon = System.Drawing.Icon;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfImage = System.Windows.Controls.Image;
using WpfImageSource = System.Windows.Media.ImageSource;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;
using WpfUserControl = System.Windows.Controls.UserControl;
using WpfWindow = System.Windows.Window;
using WpfColor = System.Windows.Media.Color;
using WpfBrushes = System.Windows.Media.Brushes;

namespace focus_desktop;

public partial class ExternalAppSelectionControl : WpfUserControl
{
    private readonly List<Choice> _choices = new();
    private bool _initialized;
    private bool _scanCompleted;
    private bool _browseInProgress;
    private bool _isActive = true;
    private CancellationTokenSource? _scanCancellation;

    public bool IsReady => _isActive && _scanCompleted && !_browseInProgress;
    public event Action<bool>? IsReadyChanged;

    public ExternalAppSelectionControl()
    {
        InitializeComponent();
        CountText.Text = "正在扫描 Windows 应用和开始菜单…";
    }

    private bool _manager = false;

#if INTEGRATION
    internal void PrepareManager(IEnumerable<ExternalAppEntry> entries)
    {
        _manager = true;
        PickerTitle.Text = "管理软件栏";
        PickerHint.Text = "勾选软件后可调整顺序。每个软件只能选择一个入口，全部取消勾选可清空软件栏。";
        SearchBox.Background = new SolidColorBrush(WpfColor.FromRgb(21, 51, 72));
        SearchBox.Foreground = SearchBox.CaretBrush = WpfBrushes.White;
        AppListBorder.Background = new SolidColorBrush(WpfColor.FromRgb(14, 41, 60));
        SearchBox.BorderBrush = AppListBorder.BorderBrush = RefreshButton.BorderBrush = BrowseButton.BorderBrush =
            new SolidColorBrush(WpfColor.FromRgb(53, 85, 104));
        RefreshButton.Background = BrowseButton.Background = SearchBox.Background;
        RefreshButton.Foreground = BrowseButton.Foreground = WpfBrushes.White;
        RefreshButton.Style = BrowseButton.Style = (Style)FindResource("NavBtn");
        foreach (var entry in entries.OrderBy(entry => entry.Order))
            AppendChoice(entry, true);
        UpdateCount();
        CountText.Text = "正在扫描 Windows 应用和开始菜单…";
    }
#endif

    public async Task InitializeAsync()
    {
        if (_initialized || !_isActive) return;
        _initialized = true;
        await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        _scanCancellation?.Cancel();
        using var cancellation = new CancellationTokenSource();
        _scanCancellation = cancellation;
        _scanCompleted = false;
        BrowseButton.IsEnabled = false;
        IsReadyChanged?.Invoke(IsReady);
        try
        {
            var scan = await ExternalAppCatalog.ScanDesktopAsync(cancellation.Token);
            if (!_isActive || cancellation.IsCancellationRequested) return;
            int processed = 0;
            foreach (var entry in scan.Entries)
            {
                if (_manager && ++processed % 32 == 0)
                {
                    await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
                    if (!_isActive || cancellation.IsCancellationRequested) return;
                }
                AddEntry(entry, out _);
            }
            UpdateNameHints();
            ShowErrors(scan.Errors.Select(error => $"{Path.GetFileName(error.Path)}：{error.Message}"));
            if (scan.Errors.Count > 0)
            {
                int missing = scan.Errors.Count(error => error.MissingTarget);
                int unresolved = scan.Errors.Count - missing;
                var summary = new List<string>();
                if (missing > 0) summary.Add($"{missing} 个失效快捷方式（目标文件不存在）");
                if (unresolved > 0) summary.Add($"{unresolved} 个无法解析的入口");
                ErrorText.Text = $"已跳过 {string.Join("、", summary)}，悬停查看详情。";
            }
            UpdateCount();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!_isActive) return;
            CountText.Text = "应用扫描失败；仍可浏览其他位置。";
            ShowErrors(new[] { ex.Message });
        }
        finally
        {
            if (_isActive && _scanCancellation == cancellation)
            {
                _scanCancellation = null;
                _scanCompleted = true;
                BrowseButton.IsEnabled = true;
                IsReadyChanged?.Invoke(IsReady);
            }
        }
    }

    public void CancelPendingOperations()
    {
        _isActive = false;
        _scanCancellation?.Cancel();
        BrowseButton.IsEnabled = false;
    }

    public List<ExternalAppEntry> GetSelectedEntries()
    {
        var selected = _choices.Where(choice => choice.IsSelected).ToList();
        return selected.Select((choice, order) => CopyWithOrder(choice.Entry, order)).ToList();
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (!_isActive || !_scanCompleted || _browseInProgress) return;

        var dialog = new WpfOpenFileDialog
        {
            Title = "选择应用快捷方式或程序",
            Filter = "应用快捷方式或程序 (*.lnk;*.exe)|*.lnk;*.exe|快捷方式 (*.lnk)|*.lnk|应用程序 (*.exe)|*.exe",
            Multiselect = true,
            DereferenceLinks = !_manager,
            CheckFileExists = true,
        };
        var owner = WpfWindow.GetWindow(this);
        if (owner == null || dialog.ShowDialog(owner) != true) return;

        _browseInProgress = true;
        BrowseButton.IsEnabled = false;
        CountText.Text = "正在解析所选应用入口，请稍候…";
        IsReadyChanged?.Invoke(IsReady);
        try
        {
            var errors = new List<string>();
            foreach (var path in dialog.FileNames)
            {
                if (!_isActive) return;
                try
                {
                    var entry = await ExternalAppCatalog.ResolveAsync(path);
                    if (!_isActive) return;
                    if (_manager)
                    {
                        var choice = UseBrowsedEntry(entry);
                        var conflict = SelectedConflict(choice);
                        if (conflict != null)
                            errors.Add(ExternalAppEntry.DescribeWindowMatchIdentityConflict(conflict, entry));
                        else
                        {
                            SearchBox.Clear();
                            choice.Check!.IsChecked = true;
                            choice.Row!.BringIntoView();
                        }
                    }
                    else if (!AddEntry(entry, out var identityConflict))
                        errors.Add(identityConflict ?? $"{Path.GetFileName(path)}：这个入口已在列表中。");
                    else if (identityConflict != null)
                        errors.Add(identityConflict);
                }
                catch (Exception ex)
                {
                    if (!_isActive) return;
                    errors.Add($"{Path.GetFileName(path)}：{ex.Message}");
                }
            }

            if (!_isActive) return;
            UpdateNameHints();
            ShowErrors(errors);
            UpdateCount();
        }
        finally
        {
            _browseInProgress = false;
            if (_isActive)
            {
                BrowseButton.IsEnabled = _scanCompleted;
                IsReadyChanged?.Invoke(IsReady);
            }
        }
    }

    private bool AddEntry(ExternalAppEntry entry, out string? identityConflict)
    {
        var sameDefinition = _choices.FirstOrDefault(choice =>
            string.Equals(choice.Entry.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
        if (sameDefinition != null)
        {
            identityConflict = ExternalAppEntry.DescribeWindowMatchIdentityConflict(sameDefinition.Entry, entry);
            return false;
        }

        var existingIdentity = _manager ? null : ExternalAppEntry.FindWindowMatchIdentityConflict(
            _choices.Select(choice => choice.Entry), entry);
        identityConflict = existingIdentity == null
            ? null
            : ExternalAppEntry.DescribeWindowMatchIdentityConflict(existingIdentity, entry);
        if (existingIdentity != null) return false;

        AppendChoice(entry, false);
        return true;
    }

    private Choice UseBrowsedEntry(ExternalAppEntry entry)
    {
        int index = _choices.FindIndex(c => string.Equals(c.Entry.Id, entry.Id, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return AppendChoice(entry, false);

        // 同一启动目标可以来自不同的快捷方式。手动重新选择应替换失效来源并保留顺序。
        var old = _choices[index];
        _choices.RemoveAt(index);
        EntriesPanel.Children.Remove(old.Row!);
        var replacement = AppendChoice(entry, old.IsSelected);
        MoveChoice(replacement, index);
        return replacement;
    }

    private Choice AppendChoice(ExternalAppEntry entry, bool selected)
    {
        var choice = new Choice(entry) { IsSelected = selected };
        _choices.Add(choice);
        RenderChoice(choice);
        _ = LoadIconAsync(choice);
        return choice;
    }

    private ExternalAppEntry? SelectedConflict(Choice choice) =>
        ExternalAppEntry.FindWindowMatchIdentityConflict(
            _choices.Where(other => other != choice && other.IsSelected).Select(other => other.Entry), choice.Entry);

    private void MoveChoice(Choice choice, int index)
    {
        _choices.Remove(choice);
        _choices.Insert(index, choice);
        EntriesPanel.Children.Remove(choice.Row!);
        EntriesPanel.Children.Insert(index, choice.Row!);
        UpdateCount();
    }

    private static string SourceLabel(ExternalAppEntry entry, bool scanned)
    {
        if (entry.ShortcutPath is not { } shortcut)
            return scanned ? "应用列表" : entry.AppUserModelId == null ? "程序文件" : "应用标识";
        bool Under(Environment.SpecialFolder folder) =>
            shortcut.StartsWith(Environment.GetFolderPath(folder) + @"\", StringComparison.OrdinalIgnoreCase);
        if (Under(Environment.SpecialFolder.StartMenu)) return "开始菜单";
        if (Under(Environment.SpecialFolder.CommonStartMenu)) return "公共开始菜单";
        if (Under(Environment.SpecialFolder.DesktopDirectory)) return "桌面";
        if (Under(Environment.SpecialFolder.CommonDesktopDirectory)) return "公共桌面";
        return "快捷方式";
    }

    private void RenderChoice(Choice choice)
    {
        var row = new Border
        {
            Background = WpfBrushes.Transparent,
            BorderBrush = new SolidColorBrush(WpfColor.FromRgb(61, 66, 75)),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(8, 7, 6, 7),
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new WpfCheckBox
        {
            IsChecked = choice.IsSelected,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 10, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(check, $"ExternalApp_{choice.Entry.Id}");
        choice.Check = check;
        AutomationProperties.SetName(check, choice.Entry.DisplayName);
        check.Checked += (_, _) =>
        {
            var selectedConflict = SelectedConflict(choice);
            if (selectedConflict != null)
            {
                choice.IsSelected = false;
                check.IsChecked = false;
                ShowErrors(new[] { ExternalAppEntry.DescribeWindowMatchIdentityConflict(selectedConflict, choice.Entry) });
                return;
            }
            choice.IsSelected = true;
            if (_manager) MoveChoice(choice, _choices.Count(item => item.IsSelected) - 1);
            else UpdateCount();
        };
        check.Unchecked += (_, _) =>
        {
            choice.IsSelected = false;
            if (_manager) MoveChoice(choice, _choices.Count(item => item.IsSelected));
            else UpdateCount();
        };

        var icon = new WpfImage
        {
            Width = 28,
            Height = 28,
            Stretch = Stretch.Uniform,
            Source = CreateFallbackIcon(),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(icon, 1);

        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        details.Children.Add(new TextBlock
        {
            Text = choice.Entry.DisplayName,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = WpfBrushes.White,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var identity = choice.Entry.AppUserModelId ?? choice.Entry.ExecutablePath ?? choice.Entry.ShortcutPath ?? "";
        var kindLabel = choice.Entry.Kind == ExternalAppEntry.PackagedAppKind ? "打包应用" : "桌面应用";
        var launchArguments = string.IsNullOrWhiteSpace(choice.Entry.Arguments) ? "默认" : choice.Entry.Arguments;
        var workingDirectory = choice.Entry.Kind == ExternalAppEntry.PackagedAppKind
            ? "打包应用默认"
            : string.IsNullOrWhiteSpace(choice.Entry.WorkingDirectory)
                ? Path.GetDirectoryName(choice.Entry.ExecutablePath ?? "") ?? "未指定"
                : choice.Entry.WorkingDirectory;
        var detailText = new TextBlock
        {
            Text = $"{kindLabel} · {SourceLabel(choice.Entry, _scanCancellation != null)} · {identity}",
            FontSize = 11,
            Foreground = new SolidColorBrush(WpfColor.FromRgb(154, 160, 166)),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        if (_manager && choice.IsSelected &&
            ((choice.Entry.ExecutablePath != null && !File.Exists(choice.Entry.ExecutablePath)) ||
             (choice.Entry.ShortcutPath != null && !File.Exists(choice.Entry.ShortcutPath))))
        {
            detailText.Text = "未找到文件 · " + detailText.Text;
            detailText.Foreground = WpfBrushes.PeachPuff;
        }
        if (choice.IsCodex) detailText.Text = "别名 ChatGPT · " + detailText.Text;
        choice.Details = detailText;
        choice.Subtitle = detailText.Text;
        details.Children.Add(detailText);
        details.ToolTip = $"身份：{identity}{Environment.NewLine}启动参数：{launchArguments}{Environment.NewLine}工作目录：{workingDirectory}";
        Grid.SetColumn(details, 2);

        var remove = new WpfButton
        {
            Content = "移除",
            Padding = new Thickness(8, 4, 8, 4),
            Background = WpfBrushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = new SolidColorBrush(WpfColor.FromRgb(154, 160, 166)),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = _manager ? "从软件栏移除，保存后生效" : "从本次候选列表移除",
        };
        remove.Click += (_, _) =>
        {
            if (_manager)
            {
                check.IsChecked = false;
                return;
            }
            _choices.Remove(choice);
            EntriesPanel.Children.Remove(row);
            UpdateNameHints();
            UpdateCount();
        };
        var actions = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        if (_manager)
        {
            WpfButton MoveButton(string title, string id, int delta)
            {
                var button = new WpfButton
                {
                    Content = title, Padding = remove.Padding, Style = (Style)FindResource("NavBtn"),
                    Background = WpfBrushes.Transparent, BorderThickness = new Thickness(0), FontSize = 13,
                    Foreground = new SolidColorBrush(WpfColor.FromRgb(99, 243, 212)),
                };
                AutomationProperties.SetAutomationId(button, $"ExternalApp{id}_{choice.Entry.Id}");
                button.Click += (_, _) =>
                {
                    var index = _choices.IndexOf(choice) + delta;
                    if (index < 0 || index >= _choices.Count || !_choices[index].IsSelected) return;
                    MoveChoice(choice, index);
                    choice.Row!.BringIntoView();
                };
                actions.Children.Add(button);
                return button;
            }
            choice.Up = MoveButton("上移", "Up", -1);
            choice.Down = MoveButton("下移", "Down", 1);
            AutomationProperties.SetAutomationId(remove, $"ExternalAppRemove_{choice.Entry.Id}");
            remove.Style = (Style)FindResource("NavBtn");
            remove.FontSize = 13;
            choice.Remove = remove;
        }
        actions.Children.Add(remove);
        Grid.SetColumn(actions, 3);

        grid.Children.Add(check);
        grid.Children.Add(icon);
        grid.Children.Add(details);
        grid.Children.Add(actions);
        row.Child = grid;
        EntriesPanel.Children.Add(row);
        choice.Row = row;
        choice.IconControl = icon;
        row.Visibility = FilterVisibility(choice, SearchBox.Text.Trim());
    }

    private static async Task LoadIconAsync(Choice choice)
    {
        if (choice.IconControl is not { } icon) return;
        var path = choice.Entry.AppUserModelId is { } id ? @"shell:AppsFolder\" + id : choice.Entry.ExecutablePath;
        BitmapSource? TryIcon(string? target)
        {
            if (string.IsNullOrWhiteSpace(target)) return null;
            try { return ExtractIcon(target); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"图标不可用 {target} ({ex.Message})");
                return null;
            }
        }
        var source = await Task.Run(() => TryIcon(path) ?? TryIcon(choice.Entry.ShortcutPath));
        if (source != null) icon.Source = source;
        else icon.ToolTip = "图标不可用";
    }

    internal static BitmapSource? ExtractIcon(string path)
    {
        if (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            if (SHParseDisplayName(path, IntPtr.Zero, out var pidl, 0, out _) < 0) return null;
            try
            {
                if (SHGetFileInfo(pidl, 0, out var info, (uint)Marshal.SizeOf<ShellFileInfo>(), 0x100 | 0x8 | 0x1) == IntPtr.Zero || info.Icon == IntPtr.Zero) return null;
                try
                {
                    var bitmap = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                        info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    bitmap.Freeze();
                    return bitmap;
                }
                finally { DestroyIcon(info.Icon); }
            }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }
        using var icon = DrawingIcon.ExtractAssociatedIcon(path);
        if (icon == null) return null;
        var source = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
            icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(32, 32));
        source.Freeze();
        return source;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr pidl, uint attributes, out uint resultAttributes);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(IntPtr pidl, uint attributes, out ShellFileInfo info, uint size, uint flags);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);

    private static WpfImageSource CreateFallbackIcon()
    {
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(
            new SolidColorBrush(WpfColor.FromRgb(76, 84, 97)),
            null,
            new RectangleGeometry(new Rect(2, 2, 28, 28), 6, 6)));
        drawing.Children.Add(new GeometryDrawing(
            new SolidColorBrush(WpfColor.FromRgb(209, 215, 225)),
            null,
            Geometry.Parse("M9,9 L23,9 L23,23 L9,23 Z M12,6 L26,6 L26,20")));
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }

    private void UpdateNameHints()
    {
        foreach (var group in _choices.GroupBy(c => c.Entry.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            var prefix = group.Count() > 1 ? "同名 · " : "";
            foreach (var choice in group)
                choice.Details!.Text = prefix + choice.Subtitle;
        }
    }

    private void UpdateCount()
    {
        var selected = _choices.Count(choice => choice.IsSelected);
        if (_manager)
        {
            for (int i = 0; i < _choices.Count; i++)
            {
                var choice = _choices[i];
                choice.Remove!.Visibility = choice.IsSelected ? Visibility.Visible : Visibility.Collapsed;
                choice.Up!.Visibility = choice.Down!.Visibility = choice.IsSelected ? Visibility.Visible : Visibility.Collapsed;
                choice.Up.IsEnabled = i > 0;
                choice.Down.IsEnabled = i < selected - 1;
                choice.Up.Opacity = choice.Up.IsEnabled ? 1 : 0.35;
                choice.Down.Opacity = choice.Down.IsEnabled ? 1 : 0.35;
            }
        }
        CountText.Text = $"已选择 {selected} 个应用 · {_choices.Count(choice => choice.Row?.Visibility == Visibility.Visible)} / {_choices.Count} 个候选";
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private static Visibility FilterVisibility(Choice choice, string query) =>
        choice.Entry.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (choice.IsCodex && ("ChatGPT".Contains(query, StringComparison.OrdinalIgnoreCase)
                || "Codex".Contains(query, StringComparison.OrdinalIgnoreCase)))
            ? Visibility.Visible : Visibility.Collapsed;

    private void ApplyFilter()
    {
        var query = SearchBox?.Text.Trim() ?? "";
        foreach (var choice in _choices)
            if (choice.Row != null)
                choice.Row.Visibility = FilterVisibility(choice, query);
        if (CountText != null) UpdateCount();
    }

    private void ShowErrors(IEnumerable<string> errors)
    {
        var messages = errors.Where(message => !string.IsNullOrWhiteSpace(message)).ToList();
        if (messages.Count == 0)
        {
            ErrorPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = "";
            return;
        }

        ErrorText.Text = string.Join(Environment.NewLine, messages.Take(4));
        ErrorText.ToolTip = string.Join(Environment.NewLine, messages);
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private static ExternalAppEntry CopyWithOrder(ExternalAppEntry entry, int order) => new()
    {
        Id = entry.Id,
        DisplayName = entry.DisplayName,
        Kind = entry.Kind,
        ShortcutPath = entry.ShortcutPath,
        ExecutablePath = entry.ExecutablePath,
        Arguments = entry.Arguments,
        WorkingDirectory = entry.WorkingDirectory,
        AppUserModelId = entry.AppUserModelId,
        Order = order,
    };

    private sealed class Choice(ExternalAppEntry entry)
    {
        public ExternalAppEntry Entry { get; } = entry;
        public bool IsCodex => string.Equals(Entry.AppUserModelId, ExternalAppCatalog.CodexAppId, StringComparison.OrdinalIgnoreCase);
        public TextBlock? Details { get; set; }
        public string Subtitle { get; set; } = "";
        public bool IsSelected { get; set; }
        public WpfButton? Up { get; set; }
        public WpfButton? Down { get; set; }
        public WpfCheckBox? Check { get; set; }
        public WpfImage? IconControl { get; set; }
        public WpfButton? Remove { get; set; }
        public Border? Row { get; set; }
    }
}
