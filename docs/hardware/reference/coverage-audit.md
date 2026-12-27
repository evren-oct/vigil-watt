# 厂商目录覆盖审计

> 生成：2026-12-27；来源：[check-vendor-coverage.py](../../../scripts/check-vendor-coverage.py)。
> 覆盖是目录与证据的核对，不是设备验证状态；逐台状态仍看 `docs/hardware/support-matrix.md`。
> `PARTIAL` = 未实现/候选已记账；`WARN` = 有未归属身份或缺证据；`BLOCKED` = 缺官方账本。

## 汇总

| 品牌 | 状态 | 官方记录 | 官方身份 | 运行条目 | 运行身份 | 已匹配 | 未匹配 | 说明 |
|---|---|---:|---:|---:|---:|---:|---:|---|
| 雷柏 | PARTIAL | 195 | 195 | 195 | 195 | 195 | 0 | 目录本身来自官方 AHUB 2.0；只能证明目录内账目一致，不能独立证明厂商目录无漏项 |
| 北通 | PARTIAL | 66 | 118 | 110 | 110 | 110 | 8 | 官方账本已存在；按 officialDevices 与 devices 的身份差集报告未接入项 |
| 迈从 | PARTIAL | 100 | 129 | 132 | 132 | 128 | 1 | 2026-12-13 身份账本切换：cardList 已并入；运行态按 identities 账本重算，candidate 不进入运行时；K7 Ultra 与 0x1018 0x0900 真机样本保留 supported |
| ATK / VXE（HUB 两组鼠标过滤器及 A98 Pro） | PARTIAL | 288 | 287 | 15 | 15 | 15 | 272 | 按 VID/PID 去重，跨协议重号须人工核对。仅统计所列来源。 |
| 狼蛛 AULA（F99 MAX 软件键盘表） | PARTIAL | 95 | 52 | 3 | 3 | 3 | 49 | 仅统计这份键盘表中有主动查询的身份，不外推共享 PID 或其他系列 |
| VGN | PARTIAL | 344 | 171 | 14 | 14 | 14 | 157 | 双端去重，运行身份仅统计有条件主动查询 |
| 雷蛇（参考账本） | PARTIAL | — | — | 119 | 119 | — | — | 按参考账本与运行事务核对，不代表官方全量或真机验证 |
| 罗技（HID++ 运行目录） | PARTIAL | — | — | 24 | 24 | — | — | 仅核对接收器、槽位上限和直连映射，配对本体及协议版本由会话确认 |

## 雷柏
- 官方口径按目录计：195 个 VID:PID / 109 台型号。
- 可认领条目：183；未实现协议：12 条 / 11 台型号。
- 未实现协议分布：`{'ohid': 1, 'status-report7-base': 7, 'telink-3228c': 2, 'telink-base': 2}`。
- 未实现型号状态：`{'candidate': 1, 'unsupported': 10}`；未归属：0。
- 只有 `telink-3228c` 的 VT2 ULTRA V2 可能需要主动查询；其余底座/无电量通道应按 `unsupported` 或 `transport` 记账。
- `supported` 能力：5 项；缺证据 0 项。
- 目录完整性：`catalog-derived`；目录内账目不等于厂商目录无漏项。

## 北通
- 官方账本：66 条 PID / 118 条身份。
- 运行目录：110 条 / 110 条身份；已匹配 110 条。
- 未匹配官方身份：8 条。
- 未匹配状态：`{'candidate': 8}`；未归属：0。
- `supported` 能力：7 项；缺证据 0 项。
- 未匹配列表：`0x0517:0x5350`, `0x20bc:0x2104`, `0x20bc:0x501e`, `0x20bc:0x502c`, `0x20bc:0x5161`, `0x20bc:0x5162`, `0x20dd:0x5161`, `0x20dd:0x5162`。

## 迈从
- 官方合并账本：100 条 / 129 个唯一 VID:PID。
- 覆盖状态：`{'candidate': 85, 'runtime-active': 11, 'runtime-passive': 4}`；未归属：0。
- 运行目录例外：4 条，状态 `{'runtime-active': 3, 'runtime-passive': 1}`。
- K7 Ultra：已按官方实现证据标 `supported`（`device:0x3837:0x1001`），处于 `runtime-active`；`0x5253:1020` 与 A7 V2 Pro+/Ultra+ 共用，需产品串确认；真机复测待做。
- `supported` 能力：14 项；缺证据 0 项。

## ATK / VXE（HUB 两组鼠标过滤器及 A98 Pro）
- 运行目录按协议统计为 `{'Mouse': 12, 'Register': 2, 'Via': 1}`。
- 另有社区实测身份 `3554:F58E`，单独校验，不计入 HUB 命中数。
- 官方过滤器重号为 `['373B:12AF']`。未登记身份不发查询，详见 ATK 品牌文档 §11。

## 狼蛛 AULA（F99 MAX 软件键盘表）
- 官方下载页 174 条是软件条目，不能按设备计数。
- 本轮新增键鼠规则分布为 `{'output': 5, 'feature': 1, 'listen': 5}`，不含原有路径、SC360 别名和 G9 监听。
- 共享接收器按产品串和集合分流。未匹配身份含有线键盘和只登记型号。

## VGN
- V HUB 网页和桌面端共 344 条，去重后 171 组 VID:PID。
- 按身份统计：`{'reference': 66, 'active': 14, 'passive': 91}`。仅主动查询计入上表运行身份，未匹配数含被动和仅登记。
- 按每族可用的最高读取方式统计：19 类，`{'passive': 5, 'reference': 5, 'active': 9}`。
- 共享接收器仍需产品串、集合等条件。仅接收不保证有帧，详见 VGN 品牌文档。

## 雷蛇（参考账本）
- 参考身份 169，分类为 `{'not-applicable': 43, 'supported': 119, 'pending': 7}`。
- 账本验证状态为 `{'not-verified': 49, 'pending-vigilwatt-hardware': 120}`，独立于运行许可。
- 运行事务分布为 `{'razer-mouse-mi0-ff-1ms': 8, 'razer-mouse-mi0-3f-1ms': 2, 'razer-mouse-mi0-1f-400ms': 3, 'razer-mouse-mi0-1f-31ms': 44, 'razer-mouse-mi0-3f-31ms': 2, 'razer-mouse-mi0-ff-60ms': 2, 'razer-mouse-mi0-3f-60ms': 2, 'razer-mouse-mi0-ff-31ms': 1, 'razer-mouse-mi0-1f-1ms': 1, 'razer-mouse-mi0-1f-60ms': 4, 'razer-dock-pro': 1, 'razer-hyperpolling-dongle': 1, 'razer-90b': 1, 'razer-mouse-mi3-1f-31ms': 3, 'razer-hid': 3, 'razer-mouse-mi3-1f-100ms': 1, 'razer-keyboard-mi3-1f-1ms': 9, 'razer-keyboard-mi2-3f-1ms': 1, 'razer-keyboard-mi2-9f-5ms': 8, 'razer-keyboard-mi3-9f-5ms': 2, 'razer-avnera-nari': 1, 'razer-avnera-ff': 1, 'razer-pa-barracuda': 1, 'razer-race-ys': 1, 'razer-pa': 1, 'razer-mtk-hyperspeed': 1, 'razer-mtk-cable': 2, 'razer-kraken-v4-report2': 1, 'razer-mtk-chroma': 1, 'razer-blackshark-v3-pro-cable': 1, 'razer-blackshark-v3-pro': 1, 'razer-blackshark-v3-cable': 1, 'razer-blackshark-v3': 1, 'razer-feature07-v3x': 2, 'razer-feature07-v3x-receiver': 1, 'razer-pa-xbox': 1, 'razer-blackshark-v3-xbox-cable': 1, 'razer-blackshark-v3-xbox': 1}`。

## 罗技（HID++ 运行目录）
- 接口角色为 `{'receiver': 23, 'direct': 1}`。
- 最大槽位和报告偏好分布分别为 `{6: 3, 4: 1, 1: 17, 2: 2}` 和 `{'short': 15, 'long': 8}`。

## 使用方式

```powershell
python scripts/check-vendor-coverage.py --all
python scripts/check-vendor-coverage.py --brand Betop --strict
```

默认模式只报告；`--strict` 对未归属身份、缺证据、重复键和 BLOCKED 品牌返回非零；已记账 candidate 不算硬错误。
