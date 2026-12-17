# Focus Desk

Focus Desk 是一款 Windows 全屏学习桌面。读讲义、查网页、写笔记时，顶部切换资料，左侧切换软件。回到首页就能看到本次目标、自由计时和番茄钟。

[下载已发布的稳定版](https://github.com/ai-lcs/focus-desktop/releases/latest) · [3.0 更新说明](docs/releases/v3.0.0.md) · [反馈问题](https://github.com/ai-lcs/focus-desktop/issues)

本文介绍 3.0。请以 GitHub Releases 页面实际列出的版本为准。

![潮汐首页的登录准备模式，左侧显示学习目标，右侧为自由计时和番茄钟](docs/images/v3/home.png)

## 第一次使用

需要 Windows x64 和 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。安装版和便携版都自带 .NET 运行环境。程序没有数字签名，下载后可用 `Get-FileHash` 计算 SHA-256，与同版本校验清单核对。

1. 安装版运行 `FocusDesk-Setup-3.0.0.exe`。便携版把 `focus-desk-portable-3.0.0.zip` 完整解压到可写目录，保留 `portable.flag`，再运行 `focus-desktop.exe`。
2. 选择学习文件夹。请把讲义和笔记放在程序及应用数据目录之外。
3. 选择网站、调整顺序，设置退出短语，再添加常用软件。也可以保留空软件栏。
4. 在登录准备页登录网站，确认退出短语，保存其他软件中的工作。此时可以使用自由计时，也可以直接退出。
5. 点击「进入专注桌面」后，程序会隐藏任务栏，固定顶部和左侧导航，并限制部分系统快捷键。**首次成功进入后，后续启动会自动进入专注桌面。**

<details>
<summary>查看网站设置界面</summary>

![在首次配置向导中添加网站并调整顺序](docs/images/v3/sites.png)

</details>

## 完成一段学习

在潮汐首页写下一个具体目标，例如「完成三道矩阵运算题」。自由计时和番茄钟可以分别开始、暂停。左下角设置可调整背景和外观。

**硬性专注**开关预选 30 分钟。点击开始后，当前工作段不能暂停、重置、改时长或提前退出。电脑睡眠时间也计入时长。结束后可从右上角「退出」输入退出短语，返回 Windows。

![硬性专注工作段内的退出提示，示例使用临时短语](docs/images/v3/hard-focus.png)

- **网页**可同时打开最多五个网站。打开第六个时，先关闭一个已有标签。
- **学习文件**支持搜索和预览 PDF、Markdown、TXT 及常见图片。文件标签不占用网站名额。再次打开已在阅读的文件会返回原标签。
- **外部软件**仍在各自的 Windows 进程中运行。启动较慢时可先切回资料，稍后再点侧栏。Word、编辑器等软件中的修改要自行保存。遇到保存弹窗，请先处理弹窗。
- **使用边界**。外部软件可以通过链接、终端或子进程打开其他程序。Focus Desk 适合自我管理，无法提供系统级安全隔离。

<details>
<summary>查看 PDF 阅读和外观设置</summary>

![在学习文件页阅读三页示例 PDF](docs/images/v3/reading.png)

![在桌面设置中更换背景和调整模糊程度](docs/images/v3/appearance.png)

</details>

## 修改设置与升级

退出专注后，从开始菜单打开「Focus Desk 设置」。便携版在解压目录运行 `.\focus-desktop.exe --configure`。可重新选择学习目录、网站、软件和退出短语，无需卸载。

| 版本 | 数据目录 | 更新方式 |
| --- | --- | --- |
| 安装版 | `%LOCALAPPDATA%\focus-desktop-dock` | 正常退出并备份数据目录，再运行新版安装程序 |
| 便携版 | 程序旁的 `focus-desktop-data` | 备份原目录，新包解压到独立目录。确认无待恢复会话后再迁移同产品线的数据，跳过会话标记 |

3.0 沿用 2.1.5 安装身份和数据位置。**请勿先卸载 2.1.5，旧卸载程序会清理数据。** 原来的首次设置标记不会触发 3.0 自动接管。个别网站可能需要重新登录。请勿同时运行两版。需要回退时，先退出并确认桌面正常，保留当前数据副本，再使用原版安装包和对应的升级前备份。

3.0 交互卸载默认保留用户数据，明确选择清除才会尝试删除当前账户的应用数据。静默卸载保留数据。请勿分享使用过的便携目录、配置、浏览器资料和日志。旧 1.0.x 的 `%LOCALAPPDATA%\focus-desktop` 不会自动迁移。

## 如果桌面未恢复

正常退出会自动恢复任务栏和工作区。若程序异常结束，先等约 20 秒。原来开启了自动隐藏时，请移到屏幕边缘检查。若仍异常，确认主程序已退出，打开「Focus Desk 设置」重试恢复。

必要时，使用开始菜单「Focus Desk 恢复」，或在发生异常的那一版程序目录运行 `.\focus-desktop.exe --restore`。请保留原目录和 `session_state.json`，恢复原显示器布局后再试。无法核验上次会话时，程序会保留记录并阻止重新接管。请勿手工删除标记。

## 构建与测试

Windows x64 上使用 .NET 10 SDK 和 PowerShell。桌面外壳使用 WPF，WebView2 负责首页和阅读页面，Win32 AppBar 管理工作区，独立守护进程在主程序异常退出后检查恢复状态。

```powershell
dotnet build src/focus-desktop/focus-desktop.csproj -c Release
dotnet run --project tests/DesktopSession -c Release
./tests/verify-uninstall-data-policy.ps1
./installer/build-release.ps1 -OutputDirectory ./release/3.0.0-candidate
```

完整打包还需 Inno Setup 6，输出目录应当尚不存在。只构建便携版可加 `-SkipInstaller`。默认构建包含真实桌面接管功能。调试界面可加 `-p:FocusPreview=Integration`。真实安装、升级、接管与崩溃测试请使用[可还原的独立 Windows 环境](tests/INSTALLER_TEST_ISOLATION.md)。

[MIT 许可证](LICENSE) · [第三方声明](THIRD_PARTY_NOTICES.md) · [更新记录](CHANGELOG.md)
