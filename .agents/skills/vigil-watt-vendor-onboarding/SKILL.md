---
name: vigil-watt-vendor-onboarding
description: Guide VigilWatt vendor/device onboarding (厂商接入, 新型号, 新协议). Use for new brands, models, protocols, JSON catalogs/specs, or contributor PRs; enforce evidence, architecture, write-safety, tests, and docs. Not for UI changes, releases, or general refactors.
---

# VigilWatt 厂商接入

这是路由和停止条件清单，不是第二份规范。`docs/` 才是权威；只链接，不复制。

## 读取顺序

1. [AGENTS.md](../../../AGENTS.md) — 硬约束。
2. [handoff.md](../../../docs/project/handoff.md) — 当前状态（§1）与待办（§4）。
3. [vendor-onboarding-process.md](../../../docs/dev/vendor-onboarding-process.md) — 六步接入流程。

按任务只读：

- 架构：[plugin-standard.md](../../../docs/dev/plugin-standard.md)。
- JSON 字段：[protocol-json.md](../../../docs/dev/protocol-json.md)。
- 写入：[safety.md](../../../docs/hardware/safety.md)。
- 参考模板：[vendor-plugin-reference-index.md](../../../docs/dev/vendor-plugin-reference-index.md)。
- 设备状态：[support-matrix.md](../../../docs/hardware/support-matrix.md) 与对应品牌/型号文档。

有 `.codegraph/` 时先用 CodeGraph，再考虑 grep 或整文件读取。

## 接入卡

先建接入卡，只问缺失字段。

| 字段 | 记录 |
|---|---|
| 设备 | 品牌、型号、设备类型 |
| 身份 | VID:PID、接口 usage page、usage、报告长度 |
| 通道 | USB 接收器、有线、BLE、经典蓝牙或本机电源 |
| 证据 | 被动帧、查询应答、官方抓包或暂无 |
| 语义 | 电量来源、充电、链路、离线、已知未知项 |
| 写入 | 不写、只读查询、握手/会话或未知 |
| 范围 | 新型号、新协议、新品牌或贡献者 PR |

如果电量来源、充电、链路、离线或证据无法从现有协议或新采集中回答，停下要采集；不要按厂商规格推断。

## 路径选择

| 情况 | 路径 | 起点 |
|---|---|---|
| 已有协议新增型号 | 只改目录 JSON | `devices[]`、测试、品牌文档 |
| 已有品牌新增协议 | 协议 JSON 或 `override` | `protocols[]`、测试、品牌文档 |
| 纯数据新品牌 | 薄 `BatteryPluginBase` 委托 `ProtocolEngine` | 雷柏模板 |
| 握手、ACK、会话、分块、多帧状态 | 插件 C#；声明 `codeFamily` | 迈从模板 |
| 一个接收器多台逻辑设备 | 接收器会话与槽位 | 罗技模板 |
| 非 HID 数据源 | 事件式 watcher | `docs/project/architecture.md` |
| 设备配置写入 | 禁止 | 停下解释 |

- 品牌级仍需要一个 `IBatteryPlugin` 类；JSON 不是零代码接入。
- 有状态协议不要硬塞 JSON。
- 单个品牌不要新增 Core 抽象。
- 罗技混合型是 R2 例外，不是默认模板。
- 不要复制雷柏 / 北通 / 罗技常量当通用默认值。

## 停止条件

遇到以下情况先停，问用户或补证据：

- 证据缺失，或协议形态不清。
- 改 Core 只能服务一个品牌。
- 请求包含 UI 改版；先出方案。
- 要写设备配置，或写入授权不清。
- 用户要求提交、推送、发布或上传；按 `AGENTS.md` 和最新一条消息的字面授权处理。
- 贡献者 PR 涉及署名；按 `AGENTS.md` 保留作者。

## 实施

1. 先 JSON/目录：VID/PID、接口指纹、偏移、码表、查询模板、能力。
2. 再插件：默认继承 `BatteryPluginBase`；C# 只留流程判断。
3. 补测试：录制帧、身份、离线、能力、零写入行为。
4. 再文档：品牌/型号文档、`protocols.md`、`support-matrix.md`、changelog，必要时 BACKLOG。

规则：

- 能力只写 `devices[].capabilities`；默认 `unverified`；`supported` 需要真机或录制帧测试。
- 写帧需要证据、明确开关、`WritesEnabled`/`CanWrite` 与退避；不要声明 `DpiWrite` / `RateWrite`。
- 设置页只列品牌级中文 `DisplayName` + 英文 `DisplayNameEn`，不带型号或品类。
- 类头与注释配额按 [comment-style.md](../../../docs/dev/comment-style.md)。
- 不要跑 `dotnet build` 或 `dotnet test`；把标准命令原文交给用户。
- 改文档后跑 `python scripts/check-doc-links.py` 和 `python scripts/check-doc-health.py`。

## 输出

返回一张紧凑接入卡，再给下一步命令和待确认项。

```text
接入卡
- 设备/范围:
- VID:PID/通道:
- 证据:
- 协议形态:
- 写入:
- 路径与模板:
- 文件:
- 测试:
- 待确认:
```

简单新型号不要新建设计文档。只有新品牌、有状态协议、接收器、Core 改动或 UI 方案才放 `docs/reviews/`。
