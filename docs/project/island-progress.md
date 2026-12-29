# 桌面灵动岛开发检查点

分支 `feat/desktop-island`，每次续作先核对 git status、git log -1 及 Actions 对应提交。状态以实际证据为准。禁止发布、改版本或代替维护者验收。

## M0 冻结

2026-12-29 基线 dev 68a11f52fc5f6f9fc19f3b79bda77dba3647b3ae。设计 #182 82f05a05ea6459e9dfed8a1f7a0d707e78d5d9dd 开放。系统 #157 5ddc7516e4187b3b3ef900d7b3f80fb21d74b37a 开放 Draft。均未合入 dev。已读取 M0–M7 规格、AGENTS、交接、架构约定、UI 与审查规则。Linux 无 .NET SDK，未跑基线编译。设计优先级为只读约束、应用色板、v1.2、历史图。原型数据不进应用。

|需求|生产落点|验收要点|
|---|---|---|
|M1 V08|IslandWindow、AppServices|工作区、缩放、焦点、全屏、释放|
|M2 V09|DeviceManager 快照、控制器、纯策略|身份、合并、暂停、固定与恢复|
|M3 V01–05|原生胶囊、快捷、四页及提醒|48 高、330/464/360/400 宽，长文案可达|
|M3 V06–07|主题资源、UiPalette、DevicePresentation|K2、状态文字、真实图标、离线优先|
|M4 N01|唯一低电入口|跨阈值仍由 Core 判断，投递复核，合并摘要|
|M4 N02–03|共享更新事务及路由|同一来源、用户确认、单渠道、无重复下载|
|M5 V10|IslandOptions、SettingsPage、托盘|默认关闭、独立保存、旧配置兼容|
|M6|共享系统服务|依赖 #157，授权及需求并集，禁重复采样|
|M7|测试、审查、人工矩阵|独立证据，未通过保持 Draft|

已批准例外：按阶段推送、单一 Draft、Windows CI，保留设计提交，独立开发后再整合系统监控历史。默认跟随系统、92% 不透明、缩放 100%、8 秒、优先岛内。M2 配置与通知纯策略先行，未验。

## M1–M5 独立开发检查点

首轮 CI 52552810619 通过，仅覆盖配置及校验基线。M1 IslandWindow 与 TransparentWindowSurface，M2 IslandController、NotificationPolicy，M3 IslandWindow.Views，M4 UpdateCoordinator、UpdateDownloadUi、TrayService，M5 SettingsPage.Island 已接线，待编译和实测。此阶段系统页明示未接入。下一步整合系统分支、补回归测试并复审。

## M6 系统集成

授权时段内整合 #157 分支 5ddc751，保留历史，未操作两个原 PR。主窗导航冲突已统一为 SelectMenu。IslandDemand 与 SystemTelemetryService 合并需求，IslandWindow.System 消费共享发布，显示监控关闭、未知、多源和流量覆盖。未新增系统采样器。CI 52553852630 在 M1–M5 编译发现 DispatcherQueueTimer 名称冲突，已收窄引用，等待复测。

CI 52554232083 编译发现 SetBorderAndTitleBar 缺参数，已显式指定无边框和无标题栏。增加 IslandTests 验证真实 0、失效身份、计时、单选路由、一次性下载许可、配置迁移及需求并集。

## M7 复核与待验收

[单一 Draft #183](https://github.com/evren-oct/vigil-watt/pull/183)。远端由 GitHub 接口创建提交，保留原设计与系统提交作为祖先。逐次校验 Git tree 与本地一致。后续以远端提交号为准。

[整合构建 52554511789](https://github.com/evren-oct/vigil-watt/actions/runs/52554511789) 对应 dee9ca59。Windows Server 2022 x64 Debug 和 Release 各 0 警告、0 错误。全量 2657 通过、0 失败、1 既有跳过 DarkrimCodecTests.RealFrames_CrcMismatch_PendingAuthorCheck。此结果只覆盖该提交。最新复测以 PR 的 Desktop Island Actions 和 PR 说明为准。

### 代码复核

- R1/R2/R7 没有新增插件、主动查询、设备配置写入、帧解析或离线判定。低电事件始终来自 Manager，后台复制后回 UI，350ms 合并，按会话、本体代次、身份、最新读数和忽略名单复查。
- R3/R4 展示层独占 UI 订阅，停止或关闭时解绑。屏幕变化由已有透明窗口过程转发，前台/系统状态在启用免打扰时每 2 秒检查一次。隐藏时释放展示需求。默认关闭，托盘入口独立。
- R5 更新失败记录日志，宿主缺失时沿用系统渠道。启动和手动复用同一协调器，确认票据只能消费一次。R6/R8 纯策略通过正式 Core 工程进入测试，未增 App 链接。
- V01–V10、N01–N03 均需下列人工验收。未来扩展页只展示规划。传感器来源不唯一时逐条列出，不能据此推断具体显卡对应温度。

### 真机矩阵（全部待测）

|场景|验收与证据|
|---|---|
|V01–V05|截取极简、常规、两种快捷、四页、紧凑提醒、确认、进度和失败。逐项比对[设计](../design/island/island-design.md)，记录 DIP 与实际缩放。无设备、长中英文名、多设备、离线、真 0、未知与充电分别核对。|
|V06–V10|Win10/11，100/125/150/200% DPI，缩放 85–125%，深浅/系统、高对比度、关动画、读屏、键盘与透明角穿透。测负坐标、拔插、缩放、调整任务栏、Explorer 重启、休眠、独占/无边框全屏、勿扰、失屏恢复。|
|N01|首条低电、阈值 0、充满、骤降、忽略、会话更换、同时低电、恢复再跨阈值、下载中降级和超时恢复。检查同一事件仅一渠道。|
|N02–03|安装版与便携版、稳定与 beta、GitHub 与 Gitee、缺说明、弱网、重试、稍后、进度收起、手动与启动并发。安装必须由维护者在隔离机器明确确认。|
|M6|系统关闭、单独启岛、贴片和页面并发、传感器授权、多 GPU、VPN、切换网卡、睡眠和日/月边界。核对更新频率与流量基线，核查原小组件、贴片、托盘。|

### 性能记录（目标，未实测）

固定电源、设备、屏幕、监控授权和网络。以关闭为基线，分别测常规、展开、手动隐藏、全屏和通知峰值。每组热身 2 分钟、记录 10 分钟。任务管理器或 WPR 记录系统口径进程 CPU 均值及峰值、私有工作集、私有字节、GPU、唤醒、线程、句柄与采样频率。目标静置 CPU 增量 ≤0.2 个百分点，私有工作集增量 ≤20 MB，无持续动画。60 Hz 下过渡目标 60 fps，P95 帧间隔 ≤33 ms。额外外设枚举、HID 请求、独立系统采样器均应为 0。持续 2 小时且启停 50 次，检查线程和句柄无单调增长。未测不得关闭 CR-204。

运行 52554849649 的构建、测试均通过，但首次真实窗口启动暴露 SubtleButtonStyle 缺失。已改用窗口局部资源并提前执行原生启动检查。新增独立设置落盘失败、负坐标和悬停测试。

[运行 52556150116](https://github.com/evren-oct/vigil-watt/actions/runs/52556150116) 在 2d14f081 通过。Windows 托管运行器两次启动 Debug，均测得常规 214×52、概览 464×310、收起 214×52 DIP，未抢前台，UI Automation 切页成功。Debug/Release 0 警告 0 错误，2660 通过、0 失败、1 既有跳过。已将垂直边距各减 2 DIP，对齐 48，并把重复的第二轮替换为 Release 极简与设备快捷，第一轮增加系统快捷。配置独立事务已验证损坏文件不覆盖、失败不改运行值。

续作先读 [Draft #183](https://github.com/evren-oct/vigil-watt/pull/183) 最新验证记录，按远端 HEAD 对应 Actions 核对。下一步按 CR-204 补 Windows 真机截图、通知交互和性能数据，未验收前保持 Draft。
