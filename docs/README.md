# 文档导航

按当前问题进入对应专题。协议事实、安全边界与排查步骤以专题文档为准；项目当前状态见 [handoff.md](project/handoff.md)，设备验证状态见 [support-matrix.md](hardware/support-matrix.md)，完整文件清单见 [INDEX.md](INDEX.md)。

[系统监控设计和开发进度](project/system-telemetry-progress.md)

## 新开发者从这里开始

不必读完所有文档，按这个顺序四份就够上手；碰通用协议引擎再加读 [protocol-engine-roadmap.md](architecture/protocol-engine-roadmap.md)。

1. [architecture.md](project/architecture.md)：模块边界、线程模型、数据存储，改代码前必看 §6「约定」。
2. [build.md](dev/build.md)：怎么构建、怎么跑、发布与打包。
3. [review-standard.md](dev/review-standard.md)：提交前的 R 清单（红线区域逐条自查）。
4. [../AGENTS.md](../AGENTS.md)：硬约束——git 红线、注释配额、只读原则。

改界面加读 [ui-style.md](dev/ui-style.md)；碰硬件协议加读 [hardware/README.md](hardware/README.md)。

## 面向使用者

- [user-guide.md](user/user-guide.md)：逐页、逐开关说明——设备列表各元素含义、四个页面的用法、托盘与小组件交互、诊断采集四步、数据存在哪。
- [release-notes.md](project/release-notes.md)：用户向更新日志，随安装包分发。

## 项目与运行机制

- [handoff.md](project/handoff.md)：当前状态、环境与待办；新会话先读。设备验证情况看 [support-matrix.md](hardware/support-matrix.md)。
- [architecture.md](project/architecture.md)：模块职责、关键设计和数据存储。
- [capture.md](project/capture.md)：设备诊断（USB/HID 采集）的流程、能力边界、包格式与验证记录。
- [code-flow.md](project/code-flow.md)：启动、设备发现、轮询和 UI 更新流程。
- [device-images.md](project/device-images.md)：产品图接入的完整手册（官方源、manifest、匹配、压缩、验证、已知坑）。
- [device-images-remote.md](project/device-images-remote.md)：产品图远端化与按需下载（已实施）。123/R2 双源、缓存、Phase 0 门槛、同步脚本与验收。
- [device-icons.md](project/device-icons.md)：设备图标选择、固定版本目录、自定义上传、规范化、着色、缓存和资源清理。
- [pointer-telemetry.md](project/pointer-telemetry.md)：DPI / 回报率遥测模型、来源口径与过期规则（雷柏 VT3 已接入，其余厂商后续）。
- [experience.md](project/experience.md)：项目经验与后续规划；不维护待办。
- [changelog.md](project/changelog.md)：按日期记录重要改动及原因。
- [contributions.md](project/contributions.md)：收进仓库的社区改动、贡献者和没有采纳的部分。
- [release-notes.md](project/release-notes.md)：用户向更新日志，随安装包分发；关于页与更新确认框读它。

## 产品设计

- [设置体验设计 v1 与 S0–S7 开发交接](design/settings/VigilWatt-Settings-Handoff.md) · 设置首页、灵动岛、系统监控、任务栏贴片和通知，附 PDF 画板与离线原型。
- [VigilWatt Island 高保真设计与交互规格](design/island/island-design.md)：C 融合风格、离线原型、视觉规则、低电量与更新提醒、后续验收。

## 架构治理

- [protocol-engine-roadmap.md](architecture/protocol-engine-roadmap.md)：通用协议引擎的定位、当前问题、M1–M6 治理阶段、完成标准与下一步；改协议引擎先读。
- [protocol-definition-standard.md](architecture/protocol-definition-standard.md)：JSON 与 C# 的高层边界、定义结构、`extends` / `override`、`schemaVersion` 与加载失败原则。
- [active-query-safety.md](architecture/active-query-safety.md)：主动查询、握手、会话帧的全局/插件/设备/运行时授权层级与测试要求。
- [device-identity-and-capabilities.md](architecture/device-identity-and-capabilities.md)：设备身份、接口匹配、多接口/接收器、能力声明与证据边界。
- [vendor-catalog-coverage.md](architecture/vendor-catalog-coverage.md)：厂商目录全量覆盖、运行认领、证据账本与跨品牌接入方案；含迈从 K7 Ultra 复盘。
- [mchose-vendor-identity-plan.md](architecture/mchose-vendor-identity-plan.md)：迈从设备身份、协议族与严格目录的直接切换方案（A 方案已实施）。
- [coverage-audit.md](hardware/reference/coverage-audit.md)：雷柏/北通/迈从/ATK-VXE/狼蛛 AULA/VGN 的目录覆盖审计结果；覆盖不是设备验证状态。
- [protocol-regression-testing.md](architecture/protocol-regression-testing.md)：Golden Frame、测试分层、主动查询授权测试与最小可靠测试集。
- [protocol-telemetry-integration.md](architecture/protocol-telemetry-integration.md)：厂商协议与统一遥测的职责边界、来源、未知值、过期与重连。

## 开发与排查

- [build.md](dev/build.md)：构建、测试、发布和环境问题。
- [runtime-pitfalls.md](dev/runtime-pitfalls.md)：HID、蓝牙、窗口、DPI 和 XAML 运行时问题。
- [monitor-identity.md](dev/monitor-identity.md)：显示器身份与名称（贴片选屏），三套 API 实测对照与降级链。
- [logging.md](dev/logging.md)：日志级别、文件位置、保留和排障用法。
- [comment-style.md](dev/comment-style.md)：代码注释规范。
- [ui-style.md](dev/ui-style.md)：界面视觉规则——状态色、来源徽标、图标、字号与卡片；颜色只表达电量状态与可操作。
- [review-standard.md](dev/review-standard.md)：审查标准、红线和闭环流程。
- [plugin-standard.md](dev/plugin-standard.md)：厂商插件的职责边界、三种架构、目录/协议 JSON 切分与提交前清单。
- [vendor-onboarding-process.md](dev/vendor-onboarding-process.md)：新厂商接入流程、实施红线与验证要求。
- [厂商接入 Skill](../.agents/skills/vigil-watt-vendor-onboarding/SKILL.md)：AI 的接入路由与停止条件；规范仍以 `vendor-onboarding-process.md` 为准。
- [vendor-plugin-reference-index.md](dev/vendor-plugin-reference-index.md)：四大厂商参考实现索引与模板选择表。

## 硬件协议与安全

**先看 [hardware/README.md](hardware/README.md)**：这一层按文档职责分了三层，写新设备文档前先确认放哪。

规则层（不属于任何品牌）：

- [support-matrix.md](hardware/support-matrix.md)：**设备支持矩阵**——逐台的验证状态、默认开关与文档入口；README、handoff、protocols 不再维护第二份状态表。
- [sources.md](hardware/sources.md)：协议、功能方案的依据、外部参考和验证范围；追溯来源先看这里。
- [protocols.md](hardware/protocols.md)：**索引**——品牌 / 型号 / VID:PID 对照表、共用号段陷阱、官方资料地图。
- [safety.md](hardware/safety.md)：硬件写入规则与事故复盘；任何写入改动前必读。
- [debugging.md](hardware/debugging.md)：官方软件抓包、HID 观测和协议验证步骤。

品牌 / 型号 / 逆向资料（42 份 md，按职责分三层）：

| 目录 | 份数 | 内容 |
|---|---|---|
| [hardware/brands/](hardware/brands/) | 23 | 一品牌一份，品牌内多套协议同份分节 |
| [hardware/devices/](hardware/devices/) | 13 | 单型号深挖（耳机、适配器、单型号鼠标） |
| [hardware/reference/](hardware/reference/) | 7 份 md + 多份数据 | 厂商软件逆向出的型号表 / 命令表 / 档位表 |

按设备找文档，先查 [support-matrix.md](hardware/support-matrix.md) 的状态与文档入口，再查 [protocols.md](hardware/protocols.md) 的 VID:PID 对照表，比翻目录快。

## 审查跟踪

- [BACKLOG.md](reviews/BACKLOG.md)：仍未修复的审查项（`open` / `doing`）。
- [2026-11-23-backlog-triage.md](reviews/archive/2026-11-23-backlog-triage.md)：BACKLOG 全量分诊表（VERIFY / BUG / EVID / WONTFIX / SOMEDAY / REFACTOR）。
- [2026-11-23-active-query-write-audit.md](reviews/2026-11-23-active-query-write-audit.md)：M2 主动查询写入点静态盘点、现有闸门与风险。
- [2026-11-23-active-query-gate-design.md](reviews/2026-11-23-active-query-gate-design.md)：M2 主动查询门控方案、能力覆盖现状与分步实施顺序。
- [beta-1-release-readiness-audit.md](reviews/beta-1-release-readiness-audit.md)：Beta 1 发版准备审计、阻塞项与社区验证清单。
- [2026-11-24-test-project-core-logic-extraction-plan.md](reviews/archive/2026-11-24-test-project-core-logic-extraction-plan.md)：测试工程去 150 条 Core `Compile Include`、抽取 `VigilWatt.Core.Logic` 的待审查方案。
- [2026-11-24-active-query-capability-coverage.md](reviews/2026-11-24-active-query-capability-coverage.md)：主动查询能力覆盖与证据盘点（未提交，待审查）。
- [2026-11-24-manual-target-probing-design.md](reviews/2026-11-24-manual-target-probing-design.md)：手动目标探测的身份、授权、ProbePlan、实例证据与实施阶段。
- [2026-12-21-protocol-governance-trace.md](reviews/2026-12-21-protocol-governance-trace.md)：本轮 S0–S6 的提交、迁移边界、离线验收与真机待验清单。
- [archive/BACKLOG-CLOSED.md](reviews/archive/BACKLOG-CLOSED.md)：已关闭审查项及结论。
- [archive/README.md](reviews/archive/README.md)：审查报告归档索引（历史代码审查、复核、注释审计和内存调查）。

## 症状速查

| 遇到的问题 | 从这里开始 |
|---|---|
| 想知道某台设备是否已支持、验证到什么程度 | [hardware/support-matrix.md](hardware/support-matrix.md) |
| 编译失败、启动了旧版本、发布文件被占用 | [dev/build.md](dev/build.md) |
| 设备读不到电量、读数异常、dongle 无响应或离线误判 | [hardware/protocols.md](hardware/protocols.md) · [hardware/debugging.md](hardware/debugging.md) |
| 蓝牙设备未出现、类型识别错误或电量为空 | [project/code-flow.md](project/code-flow.md) · [dev/runtime-pitfalls.md](dev/runtime-pitfalls.md) |
| 托盘、小组件、任务栏贴片显示或交互异常 | [dev/runtime-pitfalls.md](dev/runtime-pitfalls.md) |
| 设备列表某行变空白/变黑、点刷新后进程直接退出 | [dev/runtime-pitfalls.md](dev/runtime-pitfalls.md) §22 |
| 贴片选错屏、换显示模式后贴片不见、设置页屏幕名不对 | [dev/monitor-identity.md](dev/monitor-identity.md) |
| 准备向设备发送数据 | 先读 [hardware/safety.md](hardware/safety.md)，再查 [hardware/sources.md](hardware/sources.md) |
| 需要查看未修问题 | [reviews/BACKLOG.md](reviews/BACKLOG.md) |
| 设备没被识别、想采证据给维护者 | [project/capture.md](project/capture.md) |

## 调试脚本

临时 PowerShell / Python / P/Invoke 探针统一放在仓库根目录的 `scripts/`；用途见 [scripts/README.md](../scripts/README.md)。长期测试和工具放在 `src/tests/`，不放仓库根目录。
