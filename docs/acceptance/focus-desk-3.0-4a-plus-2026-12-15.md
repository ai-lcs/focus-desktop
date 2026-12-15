# Focus Desk 3.0 · Phase 4A+ 验收记录

2026-12-15 · Windows x64 · feature/v3-a2 · 源码 629c34a

## 结论

无锁集成预览已具备本机验收条件。**日常启动的可见窗口中位数为 1.85 秒，P95 为 2.45 秒，交付副本首次启动为 4.98 秒。** 前两项达到了本轮目标，首次启动仍慢。尚未接管 Windows 桌面或启动外部学习软件。

### 可见窗口对照

| 从创建进程到 | 上一版 4A | 本轮 4A+ | 本轮变化 |
|---|---:|---:|---:|
| 发现预览窗口，中位数 | 934 ms | 811.5 ms | 提前 122.5 ms |
| 识别到起始计时和开始按钮，中位数 | 1647 ms | 1609.5 ms | 提前 37.5 ms |
| 点击后看到暂停，中位数 | 1872.5 ms | 1852.5 ms | 提前 20 ms |
| 点击后看到暂停，P95 | 2202 ms | 2450 ms | **慢 248 ms** |
| 最慢一次 | 2495 ms | 2494 ms | 提前 1 ms |
| 成功并正常退出 | 30/30 | 30/30 | 均成功 |

- 两版使用同一台机器、同一脚本及各自的隔离目录，默认潮汐，无外部软件。2400 × 1440 物理像素、200% 缩放。每轮交换先后顺序。计时自请求创建进程开始，包含页面显示、自动识别和点击开销。P95 取升序第 29 个值。
- 仅向目标进程内的 WebView2 子窗口发送鼠标消息，使用 PrintWindow 识别已显示的开始按钮和暂停按钮。最后一轮额外等待 2.45 秒确认秒数增加，等待不计入启动耗时。每次都检查正常退出和没有桌面接管标记。
- 30 组对照里 4A+ 有 16 次更快，两版的中位数差约 1.1%。上次 4A 的 6 次测量为 2.90 秒，本轮旧版也变快了。不能把两轮差异全算成代码收益。主要可重复观察到的收益是原生窗口更早出现，整体回显差距较小。
- 最慢的一组中两版分别在 2355 和 2351 毫秒识别到初始画面，回显分别为 2495 和 2494 毫秒。本轮窗口出现至识别开始按钮的 P95 从 859 上升到 1287 毫秒，识别开始到回显的 P95 从 338 降至 308 毫秒。后续应先看窗口出现到首页实际可见的等待。不同样本的分位数不能直接相加。
- 首次打开独立测试副本单列，首次窗口 3490 毫秒，开始按钮 4767 毫秒，回显 4977 毫秒。上一版新副本本轮单次 5214 毫秒。没有重启 Windows，没有清空系统或用户缓存。首次解包、系统检查、磁盘读写和驱动唤醒的贡献没有分别证实。

### 启动实验和取舍

| 实验 | 观察及处理 |
|---|---|
| 共享环境与窗口并行 | 取得预览目录使用权后启动 WebView2，首页等待共享结果，保留配置校验。取消原有启动入口最长 3 秒的串行等待。没有预加载第三方网页。 |
| 首屏工作量 | 集成版不构造将被替换的旧番茄卡片，删除一次重复标签绘制，把首次音量读取排到布局后的空闲时段。音量图标可能短暂显示默认状态，展开时立即同步。 |
| 绘制和交互 | 首页收到第一个本机会话快照后，在下一次绘制回调开放交互。自由计时按钮仅在状态变化时更新内容。 |
| WPF 软件渲染、WebView2 禁用图形加速 | 各做短样本筛选，未看到足以改动默认渲染方式的稳定收益。保留硬件加速和原画质。 |
| 启用单文件内部压缩 | 文件从约 152.5 MiB 减至 69.0 MiB，新副本一次 3.870 秒，随后 2.609、3.140、2.908 秒。样本小且与主对照分时测量，尚无日常启动获益证据。继续使用原单文件格式。 |
| 可见窗口与离屏 | 诊断构建记录了可见窗口布局、控制器及首次回显。可见布局和等待呈现会增加时间，外部截图和输入另有开销。不能把所有差距归到 WebView2。一项仅从窗口 DC 读取局部像素的替代方法在两版各一次都未识别到开始按钮，已弃用。 |

### 连续启动和资源抽查

- 同一套源代码开启仅测试用的 StartupProbe，离屏创建窗口并向实际按钮发送输入，同时检查本机计时状态和网页回显。100 次启动、点击及正常退出均通过，中位数 1.787 秒，P95 为 1.846 秒。未达到离屏 1.5 秒的挑战目标。最慢为第 1 次 3.991 秒，进入 OnStartup 前占 2.749 秒。此项测量包含首次运行，不能代替可见窗口结果。
- 各阶段的累计中位数为进入 OnStartup 329 毫秒、开始等待共享环境 739 毫秒、原生窗口构建 883 毫秒、布局完成 1120 毫秒、WebView2 控制器就绪 1418 毫秒、页面就绪 1573 毫秒、绘制通知 1727 毫秒、计时回显 1787 毫秒。环境与布局时间存在重叠。
- 另用同一探针 EXE 的硬链接和 10 份新数据目录独立启动，成功 10/10，中位数 2.548 秒，最慢 2.608 秒。系统缓存可复用。
- 可见交付版空闲时主程序和 WebView2 共 7 个进程。未打开第三方网站，等待 8 秒后采样 4 秒，私有内存中位数 687.3 MiB，工作集 636.7 MiB，按全机归一的 CPU 约 0.12%。这是一次短时抽样，长期内存增长仍需另测。

## 稳定性与故障恢复

集成测试共 79 项检查通过。仅使用本次创建的隔离配置、回环页面及临时学习文件，测试期间未写入正式配置。

| 场景 | 本次结果 |
|---|---|
| 快速启动与退出 | 重复启动被拒绝，主实例正常。10 次窗口刚出现就关闭，均正常退出、释放目录，配置哈希未变。 |
| 初始化超时 | 模拟旧环境创建任务持续挂起，在它尚未返回时重试成功。测试旧任务后来完成，未替换当前页面。真实 WebView2 创建无法即时取消，因此对迟到结果做代次检查。 |
| 运行时不可用 | 仅给测试进程指定不存在的运行时路径。原生说明、重试及退出可用。先前两次探测过早取得 WPF 对象而未找到按钮。窗口加载后重新获取，成功调用按钮并记录了第二次尝试。这里验证的是重试入口，未卸载或重装运行时。 |
| 浏览器退出 | 在检查新建目录、浏览器启动时间及测试窗口进程编号后，实际结束该隔离 WebView2 浏览器进程。首页与网站都释放旧控件并提供重试。新的浏览器进程恢复本次目标、计时和网站访问。崩溃页面未提交的内容仍可能丢失。 |
| 单页与多页 | 单渲染进程故障及浏览器重复通知通过模拟回调检查。实际刷新首页 3 次，旧令牌、重复序号均被拒绝。另有 200 次快速切换和 200 次逐次检查，后者界面线程完成切换的 P95 为 42.55 毫秒，不含网页绘制。 |
| 首次网页和文件 | 本地网站选择处理 8 毫秒，DOM 可用 312 毫秒。TXT 文件分别为 6 和 346 毫秒。均为单次固定内容，不含公网延迟。 |
| 输入及计时 | 合成组合输入、回车、空格、修饰键、重复键和失焦检查通过。模拟跨天计时 51:04:05，首页与迷你栏一致。现有回归以虚拟时钟检查 8 小时休眠、唤醒只推进一段及暂停冻结。 |
| UI Automation | 在旧版复现 4 次 WPF 根查询缺少网页文档的情况，同一窗口切换到渲染子控件后 4 次均可点击。交付版通过独立的渲染子控件自动化脚本 5/5。此结果覆盖定位和点击，不代表完整读屏软件兼容性。 |
| 常规构建回归 | 计时、标签恢复、TXT 与 Markdown、跳过外部应用选择均通过。Dock 92 项、网址 60 项、桌面会话 6 项、卸载策略 10 项通过。 |

没有执行真实系统休眠或重启、长时间驻留、真实网站登录及视频、硬件写入、真实输入法逐键测试或跨设备缩放测试。4B 的外部程序、桌面接管及异常恢复保持待验收。未改安装版本、推送或发布。

## 复测

使用 Windows x64、.NET 10 SDK、WebView2、Python 3 和 Pillow。在仓库根目录运行以下命令。每次测试使用新的输出目录。可选参数 `--browser-exit` 会终止本次新建的隔离浏览器进程，测试真实重建。省略该参数则只注入回调。

```powershell
$qa = Join-Path $env:TEMP ("focus-qa-" + [guid]::NewGuid())
dotnet build tests/IntegrationPreview -c Release -p:FocusPreview=Integration --artifacts-path $qa
& "$qa/bin/IntegrationPreview/release/IntegrationPreview.exe" $qa --browser-exit

$tools = (Resolve-Path tests/IntegrationPreview).Path
$bench = Join-Path $qa 'bench'
dotnet publish src/focus-desktop -c Release -r win-x64 --self-contained true -p:FocusPreview=Integration -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true --artifacts-path "$qa/build" -o "$bench/delivery"
New-Item "$bench/delivery/visible-test.flag" -ItemType File
& "$tools/automation.ps1" -Folder "$bench/delivery"
```

可见窗口对照要求与本机相同的尺寸和缩放。将验收目录 evidence 中的 smoke-idle.png 与 running.png 放到 $bench 下，把原 4A 的 EXE 独立复制到 $bench/baseline，同样放置 visible-test.flag。两个预览目录须先各运行一次，随后执行以下命令。

```powershell
Push-Location $bench
python "$tools/visible.py" compare 30 baseline delivery
Pop-Location
dotnet publish src/focus-desktop -c Release -r win-x64 --self-contained true -p:FocusPreview=Integration -p:StartupProbe=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true --artifacts-path "$qa/probe" -o "$bench/candidate"
New-Item "$bench/candidate/startup-probe.flag" -ItemType File
Push-Location $bench
python "$tools/measure.py" stable warm 100 candidate
python "$tools/measure.py" freshdir fresh 10 candidate
Pop-Location
```

验收目录的 evidence 下保留 compare.jsonl、first.jsonl、stable.jsonl、freshdir.jsonl 与各项检查日志。rapid.log 与 missing.log 中保留了初次定位失败，retry-native.log 是复测记录。交付 EXE 不包含自动点击或离屏启动逻辑。

EXE SHA-256 为 `259E9DA14023A5EA04488484899FA56948B69A10E8D5D645E39EBD62EB7849DF`。
