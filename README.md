# Focus Desk

**一张 Windows 全屏学习桌面。** 把讲义、常用网站和软件放在一起，少切几次窗口，多留一点心思给手头这道题。

[下载安装版](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/FocusDesk-Setup-3.0.3.exe) · [下载便携版](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/focus-desk-portable-3.0.3.zip) · [3.0.3 更新说明](docs/releases/v3.0.3.md) · [反馈问题](https://github.com/ai-lcs/focus-desktop/issues)

[![《我只是想查个公式》开场动图，点击下载完整宣传片](docs/images/v3/film.webp)](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/Focus-Desk-3.0-v6.mp4)

**[下载完整宣传片《我只是想查个公式》](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/Focus-Desk-3.0-v6.mp4)** · 80 秒 · 1080p / 60 fps · MP4 约 50 MB

## 为什么做 Focus Desk

读讲义时碰到一个不懂的公式。刚打开浏览器，宿舍群就弹出一条消息。回完消息，顺手又看了几个视频。等切回讲义，已经忘了刚才读到哪一行。

我做 Focus Desk，最初就是为了解决这种分心。我想在开始学习前，先决定这段时间里，桌面上要留下什么。

## 用它做完一道题

假设今天的目标是「用 Python 做完最小二乘法习题」。

1. **打开讲义。** 从「学习文件」找到 PDF。讲义有独立的标签，查资料时可以留在原处。
2. **查公式。** 在顶栏切到课程网页或 NumPy 文档。你可以自己添加网址，内置浏览器会拦截白名单外的跳转。
3. **动手算。** 从左栏打开 VS Code，运行代码。想核对公式，点回刚才的讲义。写完记得在编辑器里保存。
4. **回到首页打勾。** 想知道这道题花了多久，可以用自由计时。想给自己限定一段时间，就开番茄钟。

![Focus Desk 首页，顶部是网页和学习文件，左侧是软件，右侧是计时器](docs/images/v3/home.png)

顶栏网页可以左右拖动，左栏软件可以上下拖动。松手保存顺序，拖动时按 Esc 取消。首页和学习文件的位置固定。

<details>
<summary>支持哪些文件？能同时打开几个网站？</summary>

![在独立标签中阅读 PDF 讲义](docs/images/v3/reading.png)

「学习文件」支持搜索和预览 PDF、Markdown、TXT 和常见图片。文本首屏最多载入 4 MiB，全文预览上限为 16 MiB。最多同时打开 5 个网页标签，文件标签单独计算。

网页加载失败时可以在原标签重试。网页异常重建后，程序会尝试恢复同源页面。登录回调或表单页面可能回到网站入口，未提交的内容和滚动位置可能丢失。

</details>

## 第一次使用

需要 **Windows x64** 和 [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。两个版本都自带 .NET。发布文件未签名，可用 PowerShell 的 `Get-FileHash` 核对 [SHA-256 校验值](https://github.com/ai-lcs/focus-desktop/releases/download/v3.0.3/focus-desk-3.0.3-sha256.txt)。

| 版本 | 如何启动 | 数据保存位置 |
| --- | --- | --- |
| 安装版 | 运行安装程序，从桌面快捷方式打开 | `%LOCALAPPDATA%\focus-desktop-dock` |
| 便携版 | 完整解压到可写目录，保留 `portable.flag`，运行 `focus-desktop.exe` | 程序旁的 `focus-desktop-data` |

> **从 2.1.5 升级时不要先卸载旧版。** 旧卸载程序会清理数据。请先退出程序，确认任务栏恢复并备份数据。安装版可直接覆盖安装。便携版先备份整个目录，再覆盖程序文件，保留数据目录和 `portable.flag`。两版请勿同时运行。个别网站可能需要重新登录。

首次启动时，依次完成以下设置。

1. 选择学习文件夹。把讲义和笔记放在程序及数据目录之外。
2. 勾选常用网站，或粘贴自己的课程网址。避免保存带有登录凭据的临时链接。
3. 设定并记住**退出短语**，再选择要放到左栏的软件。只用网页和文件可以跳过软件选择。
4. 在准备页登录需要的网站，保存其他软件里的工作，再点击「进入专注桌面」。

进入后，Windows 任务栏会隐藏，部分系统快捷键会受限。首次成功进入后，下次正常启动会直接进入专注桌面。

<details>
<summary>以后怎么增减网站、软件或更换壁纸？</summary>

在左下角打开设置，可以换背景、调节玻璃模糊程度，或移除软件入口。移除入口不会关闭或卸载软件。

要添加软件、调整网站、修改专注语或退出短语，请先退出 Focus Desk，再打开程序目录下的 `Tools\Configuration\Focus Desk 设置.lnk`。左下角设置会显示具体路径。便携版首次启动后会生成这个快捷方式。

![添加自定义网站并调整顺序](docs/images/v3/sites.png)

![切换背景并调节模糊程度](docs/images/v3/appearance.png)

</details>

## 怎么回到 Windows？

**平时**，点击右上角「退出」，输入自己设置的退出短语。第一次使用，建议先试一次正常退出。

**开启强制专注后**，默认预选 30 分钟，点击「开始」才生效。**工作段内无法暂停、重置、修改时长或提前退出，即使输入退出短语也一样。** 电脑睡眠时间也计入时长。

![强制专注期间的剩余时间和退出提示](docs/images/v3/hard-focus.png)

Focus Desk 用于自我管理。网站白名单只约束内置浏览器，外部软件仍可通过链接、终端或子进程打开其他程序。它不提供系统级安全隔离。

### 如果任务栏没有恢复

1. 主程序意外退出后，守护进程会尝试恢复桌面。请先等约 20 秒，留意独立恢复提示。
2. 如果仍未恢复，确认主程序已退出，从开始菜单打开「Focus Desk 恢复」，或在原程序目录运行 `.\focus-desktop.exe --restore`。
3. 保留原目录和 `session_state.json` 供程序核验。如果显示器连接或排列有变化，恢复原布局后重试。异常恢复后需要手动确认才会再次进入专注。

## 数据与反馈

3.0 卸载时默认保留当前账户的数据，交互卸载时可选择清除。旧版 1.0.x 的 `%LOCALAPPDATA%\focus-desktop` 不会自动迁移。

多屏恢复和不同软件的切换仍需更多实机验证。[提交问题](https://github.com/ai-lcs/focus-desktop/issues/new)时，请附上 Windows 版本、缩放比例和复现步骤。如果遇到自动切页，请记录发生时间和切换前后的页面或软件。请勿上传个人配置、Cookie、私人文档或使用过的便携目录。

<details>
<summary>从源码构建与测试</summary>

使用 Windows x64、.NET 10 SDK 和 PowerShell。完整打包还需要 Inno Setup 6。默认构建包含真实桌面接管功能。仅调试界面时，可在构建命令后加 `-p:FocusPreview=Integration`。

```powershell
dotnet build src/focus-desktop/focus-desktop.csproj -c Release
dotnet run --project tests/DesktopSession -c Release
./tests/verify-uninstall-data-policy.ps1
./installer/build-release.ps1 -OutputDirectory ./release/3.0.3
```

打包时使用尚不存在的输出目录。只生成便携版可加 `-SkipInstaller`。真实接管、安装升级和崩溃恢复测试请使用[独立 Windows 环境](tests/INSTALLER_TEST_ISOLATION.md)。

</details>

[更新记录](CHANGELOG.md) · [MIT 许可证](LICENSE) · [第三方声明](THIRD_PARTY_NOTICES.md)
