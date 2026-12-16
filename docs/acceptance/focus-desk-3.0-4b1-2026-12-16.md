# Focus Desk 3.0 · 4B-1 无锁软件集成验收

2026-12-16 · Windows x64 · feature/v3-a2 · 基于 272c139

本轮交付可供试用的 Integration 预览。短回归通过，启动速度仍未达标，长时间稳定性待复测。桌面接管、常驻顶栏和侧栏、完整首配留到用户验收后。

## 如何验收

1. 在可写目录解压 FocusDesk-3.0-4B1.zip，运行 Integration 下的 focus-desktop.exe。需要 WebView2 Runtime。预览未签名，数据保存在旁边的 preview-data，独立于正式版和 4A+。原始包不含测试名单或登录信息。
2. 打开左下角「设置 → 软件管理」，搜索并选中两个本机软件，也可浏览可信的 .exe 或 .lnk。调整顺序并保存，核对左栏图标。再次修改后取消，原名单应保持不变。
3. 写下目标并开始自由计时，打开网页、输入草稿，或切到学习文件。从左栏打开软件，用任务栏或 Alt+Tab 返回，检查时间和输入。将软件最小化，再点入口检查原窗口能否恢复。Windows 可能限制前台切换，可从任务栏手动切换。
4. 移除入口并重启，检查顺序与网页、学习文件设置。移除只影响入口。退出预览后已启动的外部软件应继续运行。

## 变更范围

- A2 首页仅请求打开原生管理窗口。由本机选择器处理扫描、搜索、增删和排序，保存成功后更新侧栏。保存失败或取消保留原配置。重新选择可执行文件能替换失效的同一程序快捷方式。
- 软件启动从已保存名单查找。首次点击后才监听窗口事件，优先恢复已有窗口，连续点击与启动中排序保留同一启动任务。移除全部入口或退出时释放监听。没有桌面工作区改写、键盘拦截或强制置顶。
- 软件图标在本地提取，网页访问后尝试读取站点图标，失败时显示首字。保留五个网页名额，学习文件独立。没有为了取图标预先访问网站。

## 最终交付验证

交付 EXE 的 SHA-256 为 `6B3DD1A246A28E04E63C8D8150962EA71E6275D0883C9905B6FF0B9EAD19B598`。Review 目录的 SHA256.txt 同时记录 ZIP 校验值。压缩包只含 EXE、使用说明、许可证和第三方声明。

| 验证 | 结果与边界 | Review/evidence 下的记录 |
| --- | --- | --- |
| 最终源码短回归 | 构建零警告、零错误，106 项通过。覆盖名单保存、取消与写入失败、失效快捷方式、连点与排序、移除、网页草稿、计时、首页恢复、隔离 WebView2 进程退出和重试 | build-c.log、final-integration.log |
| 真实软件 | 通过交付 EXE 的侧栏启动 Windows 字符映射表，最小化后复用同一进程，两次均取得前台。退出预览后软件继续运行，无桌面接管标记。Word、Excel、PowerPoint、VS Code 只核对图标 | real3.log |
| 前台往返 | 两个独立测试程序配合交还前台，4 次均核对前台窗口句柄。计时推进、草稿保留。启动中连点 3 次并排序只产生一个进程 | final-integration.log |
| 缩放 | 实机 200%，窗口 2400 × 1440。100%、125%、150%、200% 均模拟渲染并检查五个网页与退出入口 | header 与 rail 系列 PNG |
| 最终 EXE 抽检 | 独立目录分别配置 0、5、15 个软件，每组一次，启动到点击生效为 7.122、5.477、5.760 秒。计时推进、退出码均正常。单次样本不足以判断软件数量的影响 | finalcheck.jsonl |

未逐一手动操作系统文件对话框、真实网站登录、睡眠唤醒或跨屏缩放。测试窗口切换依靠自动化，仍需用常用软件体验任务栏和 Alt+Tab 返回。

## 对照数据与未完成项目

交替启动各 30 次，60 次均正常退出。计时从请求创建进程开始，到识别按钮并点击后看到暂停状态，包含截图与输入开销。4B-1 使用修复快捷方式重选和启动中排序之前的对照构建，逐次数据见 compare.jsonl。电池供电下测得以下结果。

| 构建 | 窗口出现中位数 | 开始按钮可见中位数 | 点击生效中位数 | 点击生效 P95 | 最慢 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 4A+ | 1.389 秒 | 2.820 秒 | 3.132 秒 | 6.855 秒 | 8.090 秒 |
| 4B-1 对照构建 | 1.443 秒 | 2.845 秒 | 3.263 秒 | 5.320 秒 | 5.369 秒 |

点击生效中位数增加约 0.13 秒，P95 缩短约 1.54 秒。中位数 ≤2 秒和 P95 ≤3 秒两个目标均未达到。电源、缓存和系统负载的影响未单独控制。早期新目录抽样出现一次 15 秒内没找到开始按钮，退出码为零，见 first.jsonl 和 copy4-failed-4.png。打包方式的样本不足以证明优势，保留未压缩的自包含单文件。

- 早期构建完成 504 次快速切换、200 次已加载页面切换、200 次侧栏折叠和 50 次连点单进程检查。已加载页面的调度耗时 P95 为 48.94 毫秒，只测 UI 调度。该轮 100 次软件切换中外部程序实际取得前台 0 次，不能计为通过，见 results.log。已修正测试程序与前台核验，最终短回归通过 4 次，完整 100 次仍待复测。
- 独立启动探针完成 39/39 次，见 stable.jsonl。按电量限制停止持续测试。100 次连续启动、20 次快速关闭、10 次全新目录启动、100 次有效前台往返和两小时驻留均未完成整组验收。

## 复测

在仓库根目录用 Windows PowerShell 或 PowerShell 7 和 .NET 10 SDK 执行。每次使用全新目录。短回归中的浏览器退出测试只针对隔离测试配置的 WebView2 进程。

```powershell
$qa = Join-Path $env:TEMP ("focus-qa-" + [guid]::NewGuid())
dotnet build tests/IntegrationPreview -c Release -p:FocusPreview=Integration --artifacts-path $qa
if ($LASTEXITCODE) { throw 'Build failed' }
& "$qa/bin/IntegrationPreview/release/IntegrationPreview.exe" $qa --browser-exit --software --quick
```

接通电源后可在新目录重跑并去掉 --quick，执行完整切换回归。退出码 2 表示前台切换次数不足。生成无锁试用版使用下列命令。

```powershell
dotnet publish src/focus-desktop -c Release -r win-x64 --self-contained true -p:FocusPreview=Integration -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true --artifacts-path "$qa/art" -o "$qa/delivery"
```

两小时驻留复测需保留本机 Review 和仓库相对路径，使用 Python、Pillow、psutil 及原机的 200% 缩放、2400 × 1440 预览窗口。接通电源并保持屏幕会话可用，从仓库根目录运行下列脚本。

```powershell
& "../output/FocusDesk-4B1/Review/两小时驻留复测.ps1"
```

脚本校验供电和交付 EXE 哈希，在独立副本开始自由计时并移出屏幕，每分钟记录进程数、私有内存和 CPU 时间，共 121 个采样点。最后检查计时是否推进和正常退出。记录保存在 Review 同级的 soak-run-* 子目录。脚本已做语法检查，本轮未完成两小时运行。

## 12 月 16 日后续修订 · Catalog 与 RailFix

Catalog 本机候选由 188 降到 113，指定名称 28/28 可搜索，图标 113/113，已排除抽检的系统目录组件和包内辅助程序。Codex 与 ChatGPT 在本机共用一个打包入口。记录见工作区 output/CatalogFix/check-final.log。

RailFix 更新设置按钮并固定首页浏览器尺寸。四次侧栏收放的界面线程调度分别为 32、22、28、23 ms，浏览器尺寸事件为 0。这些数据未测量画面呈现耗时。output/RailFix/after3.log 与 regression.log 保留了布局和 107 项通过记录。最新无锁 EXE 位于 output/FocusDesk-4B1-RailFix/Integration，SHA-256 为 23CE50649DA81B596EC9921A1CE5DD68E9C10E4D3C02D8B773A0BFA99213B944。上述修订未进行桌面接管。
