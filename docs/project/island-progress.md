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
