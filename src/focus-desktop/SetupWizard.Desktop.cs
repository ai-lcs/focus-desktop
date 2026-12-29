#if FULL_DESKTOP
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using focus_desktop.Services;
using SiteEntry = focus_desktop.Services.SiteCatalog.SiteEntry;

namespace focus_desktop;

public partial class SetupWizard
{
    private readonly List<SiteEntry> _orderedSites = [];
    private SiteEntry? _editing;

    private void InitializeDesktopSetup()
    {
        Title = "Focus Desk   /   学习桌面设置";
        FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI");
        Height = Math.Min(736, SystemParameters.WorkArea.Height);
        Resources["WzBg"] = new LinearGradientBrush(MakeBrush("#16455A").Color, MakeBrush("#071320").Color, 55);
        Resources["WzMuted"] = Resources["WzStepInactive"] = MakeBrush("#B2CBDA");
        Resources["WzAccent"] = Resources["WzStepActive"] = MakeBrush("#63F3D4");
        Resources["WzBar"] = MakeBrush("#AA061729");
        Resources["WzInputBg"] = MakeBrush("#0B2133");
        Resources["WzCardBg"] = MakeBrush("#99173E56");
        Resources["WzCardBorder"] = MakeBrush("#355568");
        Resources["WzButton"] = MakeBrush("#153348");
        Resources["WzDanger"] = MakeBrush("#FFB8A4");
        OpenFolderButton.Visibility = Visibility.Visible;
        OpenFolderButton.Click += (_, _) =>
        {
            if (!ValidateStep1()) return;
            var path = FolderBox.Text.Trim();
            if (!Directory.Exists(path))
            {
                ShowError(FolderError, "该目录尚未创建，保存设置时将自动创建。");
                return;
            }
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe")
                {
                    ArgumentList = { path }
                })?.Dispose();
            }
            catch { ShowError(FolderError, "无法打开文件夹，请确认位置和权限。"); }
        };
        ExitPhraseBox.AcceptsReturn = false;
        SiteHint.Text = "至少保留一个网站。勾选预设或添加自定义网站，再按使用习惯调整顺序。";
        SiteHeading.Text = "自定义网站与排列顺序";
        // 给有序列表分配剩余高度，避免固定高度截断靠后的站点。
        var editor = (Grid)SitesScroll.Parent;
        editor.RowDefinitions[3].Height = new GridLength(1, GridUnitType.Star);
        ((Border)editor.Parent).VerticalAlignment = VerticalAlignment.Stretch;
        SitesScroll.MaxHeight = double.PositiveInfinity;
        CancelEditButton.Click += (_, _) => ResetSiteEditor();
        ReturnButton.Click += (_, _) =>
        {
            DraftPreview.Visibility = Visibility.Collapsed;
            PreviewButton.Focus();
        };
        SkipAppsButton.Content = "使用空软件栏并保存";
        ExternalAppsPicker.PrepareManager(_draft.ExternalApps ?? []);
        ExternalAppsPicker.PickerTitle.Text = "选择软件（可选）";
        ExternalAppsPicker.PickerHint.Text = "勾选后可调整顺序，每个软件只能选择一个入口。专注时只能移除软件，添加请先退出，再打开「Focus Desk 设置」。";
    }

    private bool CheckDirectory(string folder)
    {
        try
        {
            if (!Path.IsPathFullyQualified(folder) || File.Exists(folder))
                throw new IOException();
            var existing = new DirectoryInfo(folder);
            while (!existing.Exists)
                existing = existing.Parent ?? throw new DirectoryNotFoundException();
            if (UrlFilter.IsPathUnderDirectory(existing.FullName, Paths.DataDir)
                || UrlFilter.IsPathUnderDirectory(existing.FullName, AppContext.BaseDirectory))
            {
                ShowError(FolderError, "请使用应用安装目录和数据目录以外的文件夹。");
                return false;
            }
            using var files = existing.EnumerateFileSystemInfos().GetEnumerator();
            files.MoveNext();
            using var probe = File.OpenHandle(Path.Combine(existing.FullName, Path.GetRandomFileName()),
                FileMode.CreateNew, FileAccess.Write, FileShare.None, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowError(FolderError, "无法读写此位置，请检查文件夹路径和访问权限。");
            return false;
        }
    }

    private void LoadDesktopSites()
    {
        if (_draft.Sites is { Count: > 0 })
            _orderedSites.AddRange(_draft.Sites.Where(site => site != null && !string.IsNullOrWhiteSpace(site.Id)));
        else
            foreach (var id in SiteCatalog.DefaultPresetIds)
                if (!_draft.IsLegacyConfig() || SiteCatalog.BuiltInSites[id].WhitelistDomains.Any(domain =>
                    _draft.Whitelist.Any(w => SiteCatalog.SameOrSubdomain(SiteCatalog.NormalizeDomain(w), domain))))
                    _orderedSites.Add(new SiteEntry { Id = id });

        foreach (var id in SiteCatalog.DefaultPresetIds)
        {
            var def = SiteCatalog.BuiltInSites[id];
            bool Matches(SiteEntry site) => BuiltInSitesPreset(site.Id)?.Id == def.Id;
            var check = new System.Windows.Controls.CheckBox
            {
                Content = def.Title, IsChecked = _orderedSites.Any(Matches), ToolTip = def.Url,
                FontSize = 15, Margin = new Thickness(16, 6, 16, 6), Foreground = Brushes.White
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(check, $"SetupPreset_{id}");
            check.Checked += (_, _) =>
            {
                if (_orderedSites.Any(site => site.Domains?.Any(host =>
                    def.WhitelistDomains.Concat(def.LoginDomains).Any(d => SiteCatalog.SameOrSubdomain(host, d))) == true))
                {
                    check.IsChecked = false;
                    ShowError(SitesError, "此预设与自定义网站冲突，请先移除重复网站。");
                    return;
                }
                _orderedSites.Add(new SiteEntry { Id = id });
                RefreshDesktopSites();
            };
            check.Unchecked += (_, _) =>
            {
                _orderedSites.RemoveAll(Matches);
                RefreshDesktopSites();
            };
            Grid.SetColumn(check, PresetPanel.Children.Count);
            PresetPanel.Children.Add(check);
        }
        RefreshDesktopSites();
    }

    private void RefreshDesktopSites()
    {
        HideError(SitesError);
        CustomListPanel.Children.Clear();
        for (int i = 0; i < _orderedSites.Count; i++)
        {
            var site = _orderedSites[i];
            var preset = BuiltInSitesPreset(site.Id);
            var index = i;
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetAutomationId(row, $"SetupCustomItem_{site.Id}");
            void ActionButton(string label, Action action, bool enabled = true)
            {
                var button = new Button
                {
                    Content = label, Style = (Style)FindResource("WzFooterBtn"),
                    Padding = new Thickness(11, 4, 11, 4), MinHeight = 32,
                    Margin = new Thickness(6, 0, 0, 0), IsEnabled = enabled
                };
                button.Click += (_, _) => action();
                DockPanel.SetDock(button, Dock.Right);
                row.Children.Add(button);
            }
            void Move(int offset)
            {
                _orderedSites.RemoveAt(index);
                _orderedSites.Insert(index + offset, site);
                RefreshDesktopSites();
                ((FrameworkElement)CustomListPanel.Children[index + offset]).BringIntoView();
            }
            ActionButton("下移", () => Move(1), index < _orderedSites.Count - 1);
            ActionButton("上移", () => Move(-1), index > 0);
            if (preset == null)
            {
                ActionButton("删除", () =>
                {
                    if (_editing == site) ResetSiteEditor();
                    _orderedSites.Remove(site);
                    RefreshDesktopSites();
                });
                ActionButton("编辑", () =>
                {
                    if (_editing != null)
                    {
                        ShowError(CustomError, "请先保存或取消当前编辑。");
                        return;
                    }
                    _editing = site;
                    CustomTitleBox.Text = site.Title;
                    CustomUrlBox.Text = site.Url;
                    AddSiteButton.Content = "保存修改";
                    CancelEditButton.Visibility = Visibility.Visible;
                    CustomTitleBox.Focus();
                });
            }
            row.Children.Add(new TextBlock
            {
                Text = $"{index + 1:00}    {preset?.Title ?? site.Title}      {preset?.Url ?? site.Url}",
                VerticalAlignment = VerticalAlignment.Center, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis
            });
            CustomListPanel.Children.Add(row);
        }
    }

    private void SaveDesktopSite(SiteEntry entry)
    {
        if (_editing == null) _orderedSites.Add(entry);
        else
        {
            entry.Id = _editing.Id;
            if (entry.Url == _editing.Url) entry.Domains = _editing.Domains;
            _orderedSites[_orderedSites.IndexOf(_editing)] = entry;
        }
        ResetSiteEditor();
        RefreshDesktopSites();
        SitesScroll.ScrollToBottom();
    }

    private void ResetSiteEditor()
    {
        _editing = null;
        CustomTitleBox.Clear();
        CustomUrlBox.Clear();
        AddSiteButton.Content = "添加";
        CancelEditButton.Visibility = Visibility.Collapsed;
        HideError(CustomError);
    }

    private void ShowDesktopPreview()
    {
        PreviewQuote.Text = QuoteBox.Text.Trim();
        PreviewTimer.Text = $"专注  {PomoWorkBox.Text} 分钟    /    短休息  {PomoShortBox.Text} 分钟";
        PreviewFolder.Text = $"学习文件夹    {FolderBox.Text}";
        PreviewSites.Children.Clear();
        foreach (var site in _orderedSites)
            PreviewSites.Children.Add(new Border
            {
                Background = (Brush)Resources["WzCardBg"], CornerRadius = new CornerRadius(14),
                Padding = new Thickness(24, 18, 24, 18), Margin = new Thickness(0, 0, 10, 10),
                Child = new TextBlock { Text = BuiltInSitesPreset(site.Id)?.Title ?? site.Title, FontSize = 16 }
            });
        DraftPreview.Visibility = Visibility.Visible;
        ReturnButton.Focus();
    }
}
#endif
