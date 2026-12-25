# 迈从身份与协议族切换基线（2026-12-13）

> 状态：Phase 0 只读盘点已完成；Phase 1–3 代码/数据同轮落地。
> 依据：[mchose-vendor-identity-plan.md](../architecture/mchose-vendor-identity-plan.md) §7.1 / §7.1.1、
> [support-matrix.md](../hardware/support-matrix.md)、[mchose.md](../hardware/brands/mchose.md)。
> 本轮没有启动应用、没有打开 HID、没有向任何设备发帧。所有“真机”结论均引用既有文档/PR，不新增 capture。

## 1. 基线口径

- runtime 只认 `specs/mchose.identities.json` 的 active 条目；candidate 只保留身份线索。
- `kind=transport` 永远不产生本体型号；共享 transport 有 `identityCommand` 时先 `Pending`。
- `Pending` 只允许 `0x0900` 身份查询；`Unknown` / `Ambiguous` 零写入。
- 0x4D 族不校验 checksum；keyboard-v3 的 flags 按型号落在 identities：G87 V3 `0x03`、G98 V3 `0x01`、K87 V3 `null`。
- `featureLength: 0` 在匹配器里视为“未约束”：Windows 对同一接口可能报 0 或 64，不能因此漏掉已登记设备；其它字段仍精确。

## 2. §7.1 当前支持逐行盘点

| 当前支持 | identity | 新 identityKind / 路径 | 新协议 | 状态 | 证据 / 缺口 |
|---|---|---|---|---|---|
| G87 键盘 | `41E4:2001` | transport / unique-transport-pid（唯一性待证） | `keyboard-v1` | ExactTransport，显示官方型号 `G87` | 本机真机；本体 PID 未登记，不声称本体已识别 |
| 通用 2.4G dongle（G87 V2 / G75 V2 / K87S / K99 V3） | `3837:3033` | transport / receiver-only | `cz-block` | ExactTransport，显示官方 HID 产品名 | 本机真机；无型号自报，不按 dongle PID 猜型号 |
| G87 V2 | `3837:201B` | transport / unique-transport-pid（唯一性待证） | `keyboard-v1` | ExactTransport，显示官方型号 `G87 V2` | 贡献者真机；本体 PID 未登记 |
| A7 V2 Pro | `3837:100A` | transport / unique-transport-pid（唯一性待证） | `mouse-v2` | ExactTransport，显示官方型号 `A7 V2 Pro` | 贡献者真机；`sharedBy` 唯一性仍未证明 |
| 0x4D 鼠标通道（K7 V2 Ultra+ 等） | `3837:1018` | transport + `0x0900` | `mchose-0x4d` | Pending → ReportedModel | 真机样本 `0x0900` 自报 `3837:4026`；其他 dongle 未验证 |
| K7 Ultra | `3837:1001` / `4150`、`5253:1021` | device / unique-device-pid | `mchose-k7-ultra` | ExactModel | 官方 `mouseDeviceReadOrder` / parser；真机复测待做 |
| K7 Ultra（`5253:1020`） | `5253:1020` | 无（产品串只作 Inferred） | `mchose-k7-ultra` | candidate，不进入 runtime | 与 A7 V2 Pro+/Ultra+ 共用；不写型号分支 |
| G3 V2 | `3837:4245` | transport / unique-transport-pid（唯一性待证） | `gmouse` | ExactTransport，显示官方型号 `G3 V2` | 贡献者真机；本体 PID 未登记 |
| A5 V2 Ultra | `3837:100C` | transport / unique-transport-pid（唯一性待证） | `mouse-a5` | ExactTransport，显示官方型号 `A5 V2 Ultra` | 仅实现待验；能力保持 Unverified |
| G75 Pro | `3554:FA09` | shared fingerprint / ACK | `keyboard-v1` | SharedFingerprint → ReportedModel | 贡献者真机；ACK 前不声明能力 |
| V9 Pro 耳机 | `291D:385D` | device / unique-device-pid | `headset-v9` | ExactModel | 贡献者真机 |
| X9 耳机 | `3837:6045` | device / unique-device-pid | `headset-x9` | ExactModel | 贡献者真机 |

## 3. §7.1.1 负向基线

| 项 | identity | 旧行为 | 新行为 / 用例 |
|---|---|---|---|
| G98 V3 | `2025/2026` | `devices[]` 的 `qhw`，可能走 `Claim0x4D` | active（贡献者真机 PR #121）；`0x1015 + 0x2025` 为 ReportedModel |
| K87 V3 | `2023/2024` | `devices[]` 的 `qhw`，可能走 `Claim0x4D` | candidate；`0x1015 + 0x2023` 才 ReportedModel；不单独认领 |
| G87 V2 / G75 V2 / K87S / K99 V3 本体 | `2019/2022/200F/201F` | `devices[]` 的 `qhw` | catalog 保留 candidate；runtime 不认领 |
| G3 V2 旁路 `FF06/0x0002` | `3837:4245` 其它 usage | `MouseV2` 宽兜底可能认领 | Unknown、零写入；golden negative |
| 0x1018 61 字节旁路 `FF0B/0x00C4` | `3837:1018` 其它接口 | 可能借到 0x4D 能力 | Unknown、零写入；golden negative |
| K7 旁路 `0xFF02` / feature<21 | `3837:1001` 等 | 可能误认 Feature 通道 | Unknown、零写入；golden negative |

## 4. Phase 0 数据清理结果

- `41E4:2001`、`3837:100C` 从 `devices[]` 移出，只保留 transport。
- `3837:4245` 从 `devices[]` 移出，补 transport。
- `5253:1020` 从 `devices[]` 移除，`productContains` 与代码分支删除；账本保留 candidate。
- `2025/2026` 改为 `keyboard-v3` active（PR #121 G98 V3）；`2023/2024` 保持 candidate；`2029/202A` G87 V3 active（PR #138）。
- `2019/2022/200F/201F` 及 cardList 其余未运行身份保留为 catalog candidate，不进入 identities runtime。
- `MchoseA5Codec` 的 VID/PID/reportId/码表迁入 `mchose.protocols.json` 的 `mouseA5`。

## 5. 证据缺口（待用户提供）

1. **G87 V3 已补**：PR #138 真机帧 `4D 01 03 14 00 09 00 02 37 38 29 20 … 59`，自报 `0x2029`、89%、connect=2；flags=`0x03`。
2. **G98 V3 已补**：PR #121 真机帧 `4D 01 01 14 00 09 00 00 37 38 25 20 … 5C`，自报 `0x2025`、92%、connect=2；flags=`0x01`。**K87 V3 仍缺**兄弟机样本，保持 candidate。
3. **flags 冲突已按型号处理**：G87=`0x03`、G98=`0x01`；K87 仍为 `null`。0x4D builder 对 flags 1/3 都写 checksum。
4. **0x1017**：只作为待确认假设；不要在 `0x1015` 上发 AA55。需要重枚举前后对照 capture 才能确认别名/另一形态/固件分支。
5. **唯一 transport 证明**：`41E4:2001`、`201B`、`100A`、`100C`、`4245` 目前按唯一 transport 识别，显示名取官方型号或官方 HID 产品名；若要声称本体识别，仍需本体 PID/自报证据。
6. **0x4D 其他 dongle**：`1014/1016/101C/101D` 只有官方 PID 列表，没有真机接口指纹；保持 Pending/零能力。

## 6. 本轮门禁

- `python scripts/check-mchose-identities.py`：通过（21 models / 31 identities / 13 transports）。
- `python scripts/check-protocol-hardcode.py --all`：通过。
- `python scripts/check-vendor-coverage.py --all --strict`：退出 0；MCHOSE `unmapped=1`（仅 `5253:1020` candidate），`extra=0`。
- `dotnet build` / `dotnet test`：按用户要求未执行，命令见交付说明。
