# 厂商目录覆盖审计

> 生成：2026-12-14；来源：[check-vendor-coverage.py](../../../scripts/check-vendor-coverage.py)。
> 覆盖是目录与证据的核对，不是设备验证状态；逐台状态仍看 `docs/hardware/support-matrix.md`。
> `PARTIAL` = 未实现/候选已记账；`WARN` = 有未归属身份或缺证据；`BLOCKED` = 缺官方账本。

## 汇总

| 品牌 | 状态 | 官方记录 | 官方身份 | 运行条目 | 运行身份 | 已匹配 | 未匹配 | 说明 |
|---|---|---:|---:|---:|---:|---:|---:|---|
| 雷柏 | PARTIAL | 195 | 195 | 195 | 195 | 195 | 0 | 目录本身来自官方 AHUB 2.0；只能证明目录内账目一致，不能独立证明厂商目录无漏项 |
| 北通 | PARTIAL | 66 | 118 | 110 | 110 | 110 | 8 | 官方账本已存在；按 officialDevices 与 devices 的身份差集报告未接入项 |
| 迈从 | PARTIAL | 100 | 129 | 132 | 132 | 128 | 1 | 2026-12-13 身份账本切换：cardList 已并入；运行态按 identities 账本重算，candidate 不进入运行时；K7 Ultra 与 0x1018 0x0900 真机样本保留 supported |
| VGN | PARTIAL | 155 | 142 | 5 | 5 | 5 | 0 | Issue #125 的 155 条官方设备表已导入；5 条运行态、151 条 candidate |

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
- `supported` 能力：5 项；缺证据 0 项。
- 未匹配列表：`0x0517:0x5350`, `0x20bc:0x2104`, `0x20bc:0x501e`, `0x20bc:0x502c`, `0x20bc:0x5161`, `0x20bc:0x5162`, `0x20dd:0x5161`, `0x20dd:0x5162`。

## 迈从
- 官方合并账本：100 条 / 129 个唯一 VID:PID。
- 覆盖状态：`{'candidate': 85, 'runtime-active': 11, 'runtime-passive': 4}`；未归属：0。
- 运行目录例外：4 条，状态 `{'runtime-active': 3, 'runtime-passive': 1}`。
- K7 Ultra：已按官方实现证据标 `supported`（`device:0x3837:0x1001`），处于 `runtime-active`；`0x5253:1020` 与 A7 V2 Pro+/Ultra+ 共用，需产品串确认；真机复测待做。
- `supported` 能力：14 项；缺证据 0 项。

## VGN
- Issue #125 官方设备表：155 条记录 / 142 个唯一 VID:PID。
- 运行态：5 条（含 1 条代码例外）；其余状态：`{'candidate': 151, 'runtime-active': 4}`。
- 协议族：19 类，状态 `{'candidate': 14, 'runtime-active': 3, 'unsupported': 2}`。
- 官方表只解决“厂商有哪些 VID:PID”，不证明接口指纹或电量帧已接入。

## 使用方式

```powershell
python scripts/check-vendor-coverage.py --all
python scripts/check-vendor-coverage.py --brand Betop --strict
```

默认模式只报告；`--strict` 对未归属身份、缺证据、重复键和 BLOCKED 品牌返回非零；已记账 candidate 不算硬错误。
