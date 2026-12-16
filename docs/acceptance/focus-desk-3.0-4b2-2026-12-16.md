# Focus Desk 3.0 · Phase 4B-2 Alpha 验收记录

2026-12-16 · Windows x64 · feature/v3-a2 · 4B-1 RailFix 检查点 699bd1b

**Alpha 功能开发完成，真实桌面接管待验。** 当前机器只枚举到一个活动控制台会话和系统服务会话。本轮未在日常桌面注册 AppBar、隐藏任务栏、安装专注快捷键限制或试验真实异常停机。Windows 前台切换也有未通过项，详见下文。

## 交付与使用

交付目录为工作区 output/FocusDesk-4B2。两个压缩包均已解压逐文件核对 SHA-256，解压到不同目录后两个快捷方式经 Windows Shell 解析到该目录内的 EXE。文件哈希见 SHA256.txt。

| 包 | 使用方式 | ZIP SHA-256 |
| --- | --- | --- |
| FocusDesk-3.0-Preview.zip | 日常桌面试用，运行 Preview 内的 EXE，直接退出，独立 preview-data | C4CEB9347553C4F55DB7D9149B7BE10C9AE3D044C8391FCCA9CFA537BCA2129E |
| FocusDesk-3.0-Alpha.zip | 仅供独立 Windows 测试会话，运行 DesktopAlpha 内的 EXE，独立 alpha-data | 001FC897CE49CD82B26D972087393D31FF8560DFA50DE19C7773F73D4BFE0AB6 |

需要可写目录和 WebView2 Runtime。首次进入先配置学习目录、网站、专注设置及软件。软件可为空，最多同时打开五个网页。首次登录准备阶段可直接退出。点击底部「进入专注桌面」并成功后，再次启动将自动进入。专注期间名单冻结，外观可调。在原目录用「修改配置」或 --configure 重新配置，使用「恢复桌面」或 --restore 单独恢复。不要删除恢复记录。

## 实测与证据

下列日志和截图均在交付目录 evidence 内。开发期间的失败记录与重测结果分开保留。

| 项目 | 结果 | 证据 |
| --- | --- | --- |
| 构建 | DesktopAlpha、Integration 可发布，默认稳定版、Backend、A2 均构建通过 | publish-*、build-* |
| Alpha 专项 | 最终 29 项通过。覆盖目录保护、网站编辑排序、草稿、保存与取消、空名单、配置重载、退出入口失效、禁止改名单、导航脱离与还原、四次收放浏览器零尺寸变化、模拟工作段到期、中文短语、恢复标志和损坏配置。未安装键盘限制 | alpha3.log、alpha3/*.png |
| 单文件 Alpha | 在测试配置中走完四步保存并进入登录准备，未点击进入专注。全新 --configure、已配置未首次进入、再配置均能关闭且不写会话标记 | flow2.log、finalpublished.log、configure.png、login.png、reconfigure.png |
| 恢复进程 | 交付 EXE 硬链接以 --watchdog 独立运行，模拟匹配记录握手成功，清除模拟标记后退出，拒绝不匹配的身份。未终止真实主进程 | watchdog.log |
| 无锁回归 | 107 条 PASS，包含网页草稿、浏览器退出与重试、软件管理和重复启动控制。四轮前台检查均未获授权，程序返回 2，整轮不能判定全通过 | quick.log、quick/*.png |
| 真实软件 | 无锁版从侧栏启动字符映射表，最小化后复用同一进程，两次均取得前台。退出后软件仍运行，无接管标记。第一次最小化确认超时，增加等待并重新读取窗口句柄后通过。Word、Excel、PowerPoint、VS Code 只检查图标 | real.log |
| 前台专项 | 单独用 Alpha 的窗口服务和两个自建程序测试，不占用系统工作区。被动调用 0/5 往返成功。显式聚焦测试窗口后，两轮分别取得外部前台 5/5、4/5，返回 4/5、5/5。两轮各有一次往返未完整确认。不可作为正式桌面切换通过的依据 | switch.log、switch-active.log、switch-uia.log |
| 软件包 | 重新解压逐文件对照，快捷方式解析通过 | SHA256.txt、links.log |

开发时曾发现首次保存前缺少数据目录会导致旧标记清理失败，已修复并由 alpha3 重测。初版自动化脚本在窗口创建前读取零句柄，修正等待条件后由 flow2 验证。首轮 107 条回归和字符映射表验证使用收尾前的无锁构建，后续变更包括 Alpha 登录提示和首配标记保护。以下三次抽检使用最终无锁交付文件。

### 启动抽检

由创建进程请求开始计时，直到识别开始按钮并点击后看到暂停状态，含截图与自动化开销。200% 缩放，窗口 2400 × 1440。逐次数据见 preview-final.jsonl。

| 样本 | 窗口出现 | 按钮可见 | 点击生效 |
| --- | ---: | ---: | ---: |
| 新副本和新目录 | 3.383 s | 4.575 s | 4.761 s |
| 再次启动 | 0.873 s | 2.168 s | 2.393 s |
| 再次启动 | 0.998 s | 2.305 s | 2.479 s |

三个样本均正常退出，第三次确认计时推进。两次再次启动均高于 2 秒目标。样本量不足以判断 P95，未测试系统重启后冷启动，未测桌面接管耗时。

## 独立会话待验

1. 使用全新 Alpha 副本完成配置和登录，检查进入后常驻导航、任务栏、工作区与允许的软件快捷键。分别覆盖空软件栏及有软件名单。
2. 选择 2～3 个代表性软件，检查最大化、最小化、窗口复用及约五次真实切换。收放侧栏并检查网页草稿、文件位置、计时和导航遮挡。
3. 完成普通及硬性专注退出。测试退出取消、中文输入法逐键输入、短语验证、再次启动自动进入及 --configure 修改生效。
4. 在无未保存工作的独立会话中验证一次异常终止、恢复进程、重启自愈和 --restore。确认工作区及任务栏回到初始状态，快捷键可用，无残留 AppBar，恢复记录只在确认成功后清理。第三方窗口原位置仅在正常退出时尝试还原。
5. 任一恢复失败均保持待验，保留 alpha-data 与日志。日常试用、启动专项、长时驻留和安装升级留在 Alpha 验收之后。

## 开发复测

在仓库根目录使用 .NET 10 SDK，给每次测试分配独立目录。以下专项程序只模拟进入与恢复，显示普通测试窗口，不调用桌面接管。

```powershell
$qa = Join-Path $env:TEMP ("focus-qa-" + [guid]::NewGuid())
dotnet build tests/DesktopAlpha -c Release -p:FocusPreview=DesktopAlpha --artifacts-path "$qa/build"
if ($LASTEXITCODE) { throw 'Build failed' }
& "$qa/build/bin/DesktopAlpha/release/DesktopAlpha.exe" "$qa/evidence"
```

无锁快速回归沿用 4B-1 报告中的 IntegrationPreview 命令。发布单文件时选择 FocusPreview=DesktopAlpha 或 Integration，分别使用不同的 --artifacts-path 与输出目录。
