# Focus Desk 3.0.3

**一张 Windows 全屏学习桌面。** 顶部放网页和讲义，左侧放常用软件，首页留给这次要做的事。

[下载安装版](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/FocusDesk-Setup-3.0.3.exe) · [下载便携版](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/focus-desk-portable-3.0.3.zip) · [SHA-256 校验值](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/focus-desk-3.0.3-sha256.txt) · [更新说明](docs/releases/v3.0.3.md) · [反馈问题](https://github.com/ai-lcs/focus-desktop/issues)

![Focus Desk 3.0 潮汐首页，顶部为网页和学习文件，左侧为软件栏，右侧为计时器](docs/images/v3/home.png)

我做 Focus Desk，是因为打开电脑准备学习时，最容易分心的往往是切换窗口的那几秒。想查一个公式，顺手点开了消息。等再回到讲义，已经忘了刚才读到哪一行。

在 3.0 里，我把读资料、查网页和打开软件放在了同一个工作区。比如今天要「读完第三章，用 Python 复现一个例题」，就可以把 PDF 留在文件标签里，顶部打开课程网页，左侧放 VS Code。写到一半需要核对公式，点一下就能回到讲义。

## 先选一个版本

需要 **Windows x64** 和 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。两个版本都自带 .NET 运行环境。发布文件未签名，下载后可用 PowerShell 的 `Get-FileHash` 与上方校验值核对。

| | 安装版 | 便携版 |
| --- | --- | --- |
| 开始使用 | 运行安装程序，从桌面快捷方式打开 | 完整解压到可写目录，保留 `portable.flag`，运行 `focus-desktop.exe` |
| 修改配置 | 安装目录下的 `Tools\Configuration\Focus Desk 设置.lnk` | 首次启动后，在解压目录下打开同一路径的快捷方式 |
| 数据位置 | `%LOCALAPPDATA%\focus-desktop-dock` | 程序旁的 `focus-desktop-data` |

> **从 2.1.5 升级，请先退出并备份数据，不要先卸载旧版。** 旧卸载程序会清理数据。安装版可直接运行新版安装程序。便携版请先备份整个目录，再将新版程序文件覆盖到原目录，保留数据目录和标记文件。升级前确认任务栏已恢复，两版不要同时运行。个别网站可能需要重新登录。

## 第一次进入

1. 选择学习文件夹。讲义和笔记请放在程序与数据目录之外。
2. 勾选网站或粘贴自定义网址，按使用习惯排序。课程参数和页内定位会保留，请避免保存含登录凭据的临时链接。
3. 设定并记住退出短语，选择常用软件。只用网页和文件也可以跳过软件选择。
4. 在登录准备页先登录需要的网站，保存其他软件里的工作，再点击「进入专注桌面」。

进入后，Windows 任务栏会隐藏，部分系统快捷键会受限。**首次成功进入后，后续正常启动会自动进入专注。** 左下角设置可调整外观、从软件栏移除入口，也会显示完整设置的路径。移除会保存，不会卸载或关闭软件。添加软件、调整网站、修改专注语或退出短语，请先退出再打开完整设置。

<details>
<summary>查看网站设置和桌面外观</summary>

![添加自定义网站并调整顺序](docs/images/v3/sites.png)

![在首页更换背景并调节模糊程度](docs/images/v3/appearance.png)

</details>

## 学习时怎么用

| 想做什么 | 操作 |
| --- | --- |
| 记录学习时间 | 首页写下目标，开始自由计时。番茄钟可以独立运行。 |
| 查资料 | 最多同时打开 5 个网页标签。加载较慢时可以继续等待或重新打开。 |
| 调整顺序 | 左右拖动网页标签，上下拖动软件图标。松手保存，拖动时按 Esc 取消。 |
| 阅读讲义 | 从「学习文件」搜索 PDF、Markdown、TXT 和常见图片。文件标签不占网页名额。文本首屏最多载入 4 MiB，全文预览上限为 16 MiB。 |
| 写代码或笔记 | 点击左侧软件图标。外部软件独立运行，文档仍需自行保存。遇到保存或确认弹窗时请先处理弹窗。 |
| 回到 Windows | 点击右上角「退出」，输入设定的退出短语。 |

![通过独立文件标签阅读 PDF 讲义](docs/images/v3/reading.png)

### 开启强制专注前

强制专注预选 30 分钟，点击开始才生效。**工作段内无法暂停、重置、修改时长或提前退出。** 电脑睡眠时间也计入时长。第一次使用建议先用普通番茄钟，熟悉退出流程。

![强制专注期间的退出提示和剩余时间](docs/images/v3/hard-focus.png)

Focus Desk 适合自我管理。外部软件仍可通过链接、终端或子进程打开其他程序，无法提供系统级安全隔离。

## 异常退出后怎么办

正常退出会恢复任务栏和工作区。如果主程序意外退出，守护进程会尝试恢复桌面。请先等约 20 秒，再检查任务栏。若界面持续无响应，请留意独立恢复提示。

如果桌面仍未恢复，确认主程序已退出，使用开始菜单中的「Focus Desk 恢复」，或在原程序目录运行 `.\focus-desktop.exe --restore`。若显示器连接或排列已变化，请恢复原布局后重试。保留原目录和 `session_state.json`，以便程序核验会话。异常恢复后需要手动确认才会再次进入专注。

网页异常重建时，程序会尝试恢复适合重新打开的同源页面。登录回调、表单提交等页面可能回到网站入口。未提交的内容和滚动位置可能丢失。多屏恢复和不同软件的启动行为仍需更多实机验证。

## 数据与卸载

3.0 卸载默认保留当前账户的数据，交互卸载时可主动选择清除。旧 1.0.x 的 `%LOCALAPPDATA%\focus-desktop` 不会自动迁移。反馈问题时请附上系统版本、缩放比例和复现步骤，避免上传配置、Cookie、私人文档或使用过的便携目录。

## 从源码构建

使用 Windows x64、.NET 10 SDK 和 PowerShell。完整打包还需要 Inno Setup 6。默认构建包含真实桌面接管功能。只调试界面时可在构建命令后加 `-p:FocusPreview=Integration`。

```powershell
dotnet build src/focus-desktop/focus-desktop.csproj -c Release
dotnet run --project tests/DesktopSession -c Release
./tests/verify-uninstall-data-policy.ps1
./installer/build-release.ps1 -OutputDirectory ./release/3.0.3
```

打包时请使用尚不存在的输出目录。只生成便携版可加 `-SkipInstaller`。真实接管、安装升级和崩溃恢复测试请使用[独立 Windows 环境](tests/INSTALLER_TEST_ISOLATION.md)。

[更新记录](CHANGELOG.md) · [旧版 2.x 演示视频](https://ai-lcs.xyz/assets/focus-desk-demo.mp4) · [MIT 许可证](LICENSE) · [第三方声明](THIRD_PARTY_NOTICES.md)
