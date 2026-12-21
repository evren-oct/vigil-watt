# 协议治理执行追踪（S0–S6）

> 基线：`dev` / `9435ccd554d5378f45ccd7396fc45394b84d0d2c`（2026-12-21）。
> 本记录只汇总 B+ 执行结果、证据与边界；行为规则仍在 `architecture/`、`hardware/` 与 `dev/` 专题文档。

## 1. 提交与状态

本地提交（未推送、未创建远程 Release）：

- `0bfbd38` S0-A 北通主动查询许可与能力分离
- `5ad83ee` S0-B Pulsar/VGN 冲突候选隔离
- `80153bf` S0-C HECATE 安全文档对齐
- `401de3c` S1 重叠身份纯裁决与 FA09 单一持有者
- `401b617` S2 操作许可与能力分离
- `5272779` S3 HID 写终态与旧会话保护
- `a6907a8` S4 17 字节协议公共构帧
- `d8a8248` S5 自报身份变化后的能力清理

| 阶段 | 结果 | 说明 |
|---|---|---|
| S0 | 完成 | A/B/C 三个局部安全修复各自提交 |
| S1 | 完成 | `DeviceOwnershipSnapshot` 纯裁决；VGN 精确路由；FA09 单一持有者 ACK 路由 |
| S2 | 完成已授权范围 | Betop/Mchose 操作许可；`ProtocolEngine.activeAllowed` 默认拒绝；其它直接 HID 插件列入未迁移清单 |
| S3 | 完成核心与重试敏感路径 | `HidWriteOutcome`、超时隔离、会话 ID、ATK/VGN/QueryRunner 迁移 |
| S4 | 完成 | `Vendor17Frame` 与 `Pulsar17Query`；不合并响应解析 |
| S5 | 完成目标范围 | 迈从身份变化清理旧能力/协议；既有身份/连接模型保持 |
| S6 | 完成离线结项 | 全量构建/测试、追踪、接入演练与真机待验清单 |

映射：ADR-01→S1；ADR-02→S0-A/S2；ADR-03→S4；ADR-04→S3；ADR-05→S5；ADR-06→逐阶段提交与验收。
F-01→S0-B/S1；F-02→S0-A/S2；F-03→S1；F-04→S2；F-05→S2；F-06/07/08→S3；F-09/10→S2/S6；
F-11→S0-C；F-12→S4。R-01 基线、R-02 纯裁决、R-03 证据 JSON、R-04 路径清单、R-05 回滚点、
R-06 Beta 边界均落在本记录与各提交中。

## 2. 关键差异

- 北通 `5158` 保留 `02 15` 查询；`5159` 保留广播解析但静默时不发送；`5191` 无主动许可。
- `3554:FB56/FB57` 的 VGN y2 精确接口不再落入 Pulsar 宽候选；VGN 关闭时无人认领。
- `3554:FA09` 不再使用 2 秒等待或“谁先响应”：纯裁决只路由给一个已启用持有者，ACK 确认前不发布电量，
  正确品牌关闭时不回退。
- 迈从能力 `batteryRead=supported` 不自动授权 DPI/回报率；当前没有独立许可的 0x4D 指针查询零发送。
- `ProtocolEngine` 主动查询默认 `false`；只有显式许可才发送。
- 写超时或提交后失败返回 `InFlightUnknown` 并隔离句柄，不能换 report ID、换控制传输或盲重发。
- 自报身份变化会清除旧协议/型号缓存并重算能力；未收录身份回到 `Unverified`。

保持不变的契约：设备 ID、默认插件开关、既有命令字节、响应偏移、品牌独立解析、被动监听、离线策略、
熔断/退避预算（除安全收紧）、连接遥测来源与未知值语义。未修改 UI、版本号、发布配置或设备配置写入。

## 3. 未迁移路径与边界

操作级 `activeOperations` 目前只覆盖 Betop 与 Mchose；其它直接 HID 插件仍保留原有插件开关、
接口匹配、`CanWrite` 和写终态保护，未逐个扩展操作许可，原因是缺少逐操作真机证据，不能用
“能解析”或“同协议”替代授权。后续按品牌补证据后再迁移，不得直接批量打开。

Logitech HID++ 保留专用会话、通知分流、`HidppIO.WritesAllowed`、熔断和槽位/接收器身份；
不得用通用 17 字节组件或统一同步请求替代。Rapoo 被动零写入、Betop 广播优先、Mchose 默认关闭
均未放宽。人工采集发帧仍是独立人工授权路径，不继承常规轮询许可。

## 4. 下一厂商接入演练

以 JSON 数据协议为例，新增厂商只需：品牌插件继承 `BatteryPluginBase`；新增品牌目录与协议规格 JSON；
在目录为已证实操作显式填写 `activeOperations`；补接口匹配、开关默认值、Golden Frame 与零发送测试；
补品牌/支持矩阵文档。无需修改 `DeviceManager`、`ProtocolEngine` 或 `DeviceOwnershipSnapshot`。
若协议是已逐字节证实的 17 字节固定请求，可复用 `Vendor17Frame`；响应解析、身份和许可仍留在本品牌。
该演练不新增真实厂商、型号或通信权限。

## 5. 构建、测试与离线断言

执行命令：

```powershell
dotnet build VigilWatt.sln -c Debug
dotnet test src/tests/VigilWatt.Core.Tests --no-build --filter "<专项过滤>"
python scripts/check-protocol-hardcode.py
python scripts/check-doc-links.py
python scripts/check-doc-health.py
```

已完成的专项回归包含：Betop 49、S1 55、S2 55、S3 113、S4 86、S5 48 项通过（过滤范围不同，
不是全量总数）；所有阶段构建均为 0 警告 0 错误。零发送断言覆盖 5159 静默、Pulsar/VGN 拒绝目标、
FA09 错误/缺失 ACK、Mchose 无 DPI/Rate 许可、ATK/VGN 提交后失败、释放后旧会话和默认引擎拒绝。
最终全量纯软件测试：**2127 通过 / 3 失败 / 1 跳过**。3 个失败均是基线已有的无关项：
`ProtocolSpecLoaderTests` 仍把迈从协议数写成 9（当前 11）、`DeviceImageDownloaderTests` 的 HTML
错误文案断言、`DeviceIconImageCodecTests` 的裁剪像素断言；本轮治理专项全部通过。文档健康检查
（链接、锚点、表格、孤儿文档、编号）0 问题。未启动应用、未打开或通信真实设备。

## 6. 真机待验证

以下均未在本次执行中打开或通信真实设备：

- Betop `20BC:5159`：静默时主机保持零发送，广播仍更新；`5158` 有线查询不回归；`5191` 不主动查询。
- Pulsar `3554:F508` 与 VGN `3554:FB56/FB57`：两插件四种开关组合、插拔/重连、同接口多集合均不误发。
- FA09：AULA F99/F99 Pro、凌豹 K98、迈从 G75 Pro 分别验证 ACK 正确/缺失/错误、ACK 前电量帧、
  正确品牌关闭不回退、无 2 秒等待。
- Mchose 0x4D：电量仍工作；DPI/回报率在无独立许可时零发送；Pending 身份查询在关闭/熔断/退避时零发送。
- ATK FF02：超时后不切控制传输；VGN：超时后不切 report ID；既有正常设备读数、间隔和预算不变。
- HECATE `35BB:D00B` 与 `35BB:D3FB`：两个开关独立，D00B 主动查询只在 `Hecate` 开启时发生，
  D3FB 只在 `HecateWireless` 开启时发生。
- 罗技 Bolt/Unifying/LIGHTSPEED/Nano 槽位、通知分流与多接口；Rapoo 被动心跳；各既有支持设备的
  在线/离线、充电、历史与设备 ID 不变。

## 7. Beta 与回滚

本次不改变版本、不打包、不发布。技术结论：离线安全门控与回归已完成；上表真机项和未迁移操作许可
仍是后续风险，不据此宣称 Beta 可直接发布。回滚按阶段提交粒度进行；不得回滚已证实的零发送与
ACK 门控来恢复未授权通信。
