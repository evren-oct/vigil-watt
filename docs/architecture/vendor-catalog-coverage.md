# 厂商目录全量覆盖与设备接入方案

> 状态：方案（2026-12-01，2026-12-03 修订）；只读覆盖审计脚本已落地；Rapoo/Betop 的严格目录开关已加但尚未启用，当前仍保留形态兜底，运行协议帧未改。
> 2026-12-03：K7 Ultra 的官方 Feature `0x11/0x06` 路径已实现并进运行目录；维护者裁定官方客户端完整实现可作为支持证据，四个条目已标 `supported`，真机读数只作复测。
> 当前审计：Rapoo 195/109（11 台未实现，已记 candidate/unsupported）、Betop 66 PID/118 身份（6 PID/8 身份未接入，已记 candidate）、Mchose 合并账本 99 条（5 运行态/56 被动/38 candidate，另有 7 条运行目录例外；历史口径 97 条）、VGN 155 条官方账本（5 运行态/151 candidate）；详见 [coverage-audit.md](../hardware/reference/coverage-audit.md)。
> 硬约束：**不改协议帧、命令码、校验、握手顺序，也不改 `devices[]` / `transports[]` 的运行时语义。**
> 厂商全量数据放在独立只读账本里，只用于核对、导入和验收；运行时代码仍只读现有目录。

## 1. 结论先行

| 问题 | 结论 |
|---|---|
| 迈从 K7 Ultra 为什么以前能认、现在不认 | 旧版可能是 `MouseV2` 形态兜底把它“捞”了出来；新版主动查询白名单挡住未登记接口后，它就消失了。官方 JS 已确认它走 Feature `0x11/0x06`，不是 `0x4D`，也不是 K7 V2 Ultra+ 的 `0x1018`。现在已按精确身份接入（`5253:1020` 需产品串确认），并据官方实现标 `supported`；真机读数只作复测。 |
| 这是不是只漏了一台 | 不是。厂商记录 97 条，运行目录此前 63 条 `devices[]` + 10 条 `transports[]`；K7 Ultra 四个身份此前都不在目录。26 条耳机/音箱记录目前只有 V9 Pro、X9 两条运行条目。 |
| “厂商有”是不是等于“我们能跑” | 不等于。厂商有型号名、productKey、协议族，不等于我们有这台设备的 USB 身份、HID 接口指纹、电量帧和真机证据。全量接入必须把这三层分别闭环。 |
| 能不能恢复旧兜底先把 K7 Ultra 救回来 | 不建议。恢复 `MouseV2 >= 60` 和未知接口 `0x4D` 试探测，会重新引入对未登记接口写帧的风险，也会继续掩盖目录缺口。正确顺序是：先补账本，再按精确接口接入，最后删兜底。 |
| 报告里的“全量”哪里错了 | 过去的“全量”实际是“厂商资料盘点”，不是“运行覆盖全量”。这个口径必须改成可机器核对的账本；未登记、仅资料、待验证、不支持都要有明确状态。 |
| 接下来先做什么 | K7 Ultra 代码与目录已接，`batteryRead` 已按官方实现升 `supported`；下一步做真机复测，再把同一模型推广到雷柏、北通、VGN；罗技、ATK、GameSir 按各自的发现策略接入，不强行套目录白名单。 |

## 2. 事实与差距

### 2.1 迈从当前账本

厂商侧的四类记录合计 97 条：

| 类别 | 厂商记录数 | 说明 |
|---|---:|---|
| CZ 族键盘 | 30 | `cardList.json`，厂商接口 `0xFF00/0x0001` 或 V3 的 `0xFF80/0x01` |
| BY 族键盘 | 18 | `Pat` 会话密码表 |
| 鼠标 | 23 | `Vb` 规格表，本体 PID 与 1K/8K dongle PID 分开 |
| 耳机 / 音箱 | 26 | 多条 productKey，部分走音频驱动/APO，不一定有 HID 电量通道 |

运行侧当前是：

| 项 | 当前值 |
|---|---:|
| `devices[]` | 67 |
| `transports[]` | 10 |
| 协议分布 | `qhw` 53、`mchose-0x4d` 4、`mchose-k7-ultra` 4、`keyboard-v1` 2、`gmouse` 1、`headset-v9` 1、`headset-x9` 1、`mouse-a5` 1 |
| 声明 `batteryRead=supported` 的传输通道 | 5 条：`3837:1018`、`3837:100A`、`3837:3033`、`3837:201B`、`41E4:2001` |
| 声明 `batteryRead=supported` 的本体条目 | 4 条：V9 Pro、G75 Pro、G3 V2、X9 |

这些数字不能直接相减得出“漏了 24 台”：

- 97 是厂商 productKey / 型号记录；
- 63 是运行时按 VID/PID 认领的本体条目；
- 10 是共用 dongle / 传输通道；
- 同一条厂商记录可能对应本体 PID + 多个 dongle PID，也可能只是一个别名；
- 一条耳机 productKey 可能根本没有 HID 电量通道。

但有一件事是确定的：**当前没有一份逐条覆盖账本，能证明 97 条厂商记录都有归属。**

### 2.2 K7 Ultra 的具体缺口（2026-12-03 修订）

旧文说“K7 Ultra 只出现在 productKey 示例里”不准确。官方 M HUB WEB 运行时 JS 已给出完整只读路径：

- `mouseDeviceReadOrder = "11 06 00×19"`；
- `mouseDeviceReadParser`：`uint16 vid / uint16 pid / uint32 fwVersion / bit3 connectMode /
  bit1 connectStatus / bit4 reserved / uint8 batteryLevel / uint8 chargeStatus`；
- `newMouseFilters` 登记 `0xFF01` / `0xFF0B`；
- `mouseDiffConfig["MCHOSE K7 Ultra"].pids = ["16720","4097","4129","4128"]`；
- productKey 对应 `3837:1001`、`3837:4150`、`5253:1020`、`5253:1021`；其中 `5253:1020`
  与 A7 V2 Pro+ / A7 V2 Ultra+ 共用，必须产品串含 K7 Ultra 才认领。

所以 K7 Ultra 的正确链路是 **Feature `0x11/0x06`**，不是 `0x4D`，也不是 K7 V2 Ultra+
（`0x4028` / `0x1018`）那条链路。旧版若曾被认出，最可能是 `MouseV2 >= 60` 兜底误打误撞；
它不能反过来证明 `0x4D` 可用。

当前实现状态：

- `mchose-catalog.json` 已加四个 `mchose-k7-ultra` 运行条目；
- `MchoseInterfaceClassifier` 已按身份 + 厂商页 + Feature ≥21 精确判为 `MouseK7Ultra`；
- `MchosePlugin` 的 K7 Ultra 族 / `MchoseK7UltraCodec` 已接官方帧与字段；
- `batteryRead` 已按官方客户端完整实现标 `supported`，`MchoseActiveQueryPolicy` 允许精确接口主动查询；
- 真机读数只作回归，不再作为启用门槛；仍不恢复任何未知接口兜底。

### 2.3 为什么厂商数据不能直接变成运行能力

| 厂商数据 | 运行所需 | 差距 |
|---|---|---|
| 型号名、productKey | USB 枚举 VID/PID | productKey 不一定是 USB 身份，可能是营销键或配对身份 |
| 本体 PID | HID 接口指纹 | 还需要 usage page/usage、IN/OUT/FEATURE 长度、report ID、路径片段 |
| 共用 dongle PID | 本体身份 | 一个 dongle 承载多型号，必须靠 `0x0900` 自报、产品串或槽位区分 |
| 厂商协议族 | 我们的协议实现 | 官方 `driver` / `dbt` / `Vb` 名字不等于 VigilWatt 的协议名 |
| 协议族支持电量 | 逐型号能力 | 同一协议族可能不同固件、不同接口、不同充电码，不能跨型号继承 |
| 耳机 productKey | HID 电量帧 | 很多耳机走 USB Audio + APO，根本没有 HID 电量命令 |

一句话：**厂商数据回答“官方认哪些型号”，不自动回答“这台机器上的哪条 HID 接口能读电量”。**

厂商客户端能显示电量，也不等于它通过 HID 读电量：它可能走私有服务、音频驱动、云端账户或 UI 缓存。
因此“厂商软件能显示”只能算线索，不能直接写成我们的 `supported`。

## 3. “全量”的定义

以后文档和报告里禁止把三种“全量”混用：

| 口径 | 定义 | 通过标准 |
|---|---|---|
| **厂商全量** | 厂商目录里的每条记录都有唯一归属 | `unaccounted = 0`；每条记录只能落在已接入、仅资料、待验证、不支持、共用传输、别名之一 |
| **运行全量** | 所有运行条目都有精确身份、接口指纹和协议 | 不存在“只靠形态兜底”的运行条目；未登记接口不认领 |
| **验证全量** | 所有 `supported` 能力都能追到真机读数、真实录制帧或官方客户端完整实现 | `supportedWithoutEvidence = 0`；S4 不能升级为 `supported` |

“全量”不等于“97 台都能读电量”。正确的说法是：

> 迈从厂商目录 97 条已全部记账；其中 N 条运行接入，M 条被动/候选，K 条明确不支持，0 条未归属。

### 3.1 硬不变量

1. 每条厂商记录必须有且只有一个覆盖状态。
2. 每个运行条目必须有来源：厂商记录、明确的历史例外，或某个自描述/动态身份策略。
3. 每个 `supported` 能力必须有 S1/S2/S3 证据指针；S3 必须是官方客户端完整实现，并记录版本/路径。
4. 未登记 PID、未匹配接口、`unverified` 能力一律零主动写入。
5. `transports[]` 只描述通道，不冒充型号；`devices[]` 只放能认领的本体条目。
6. 不从 dongle PID 反推型号，不按 VID 泛化，不按系列继承能力。
7. 不改协议 JSON 的帧语义来“适配”目录缺口。

### 3.2 覆盖状态词表

| 状态 | 含义 | 是否参与认领 | 是否允许主动查询 |
|---|---|---|---|
| `runtime-active` | 精确目录命中，接口匹配，能力有证据 | 是 | 只有对应能力 `supported` 时允许 |
| `runtime-passive` | 精确目录命中，但只能被动听或尚未验证主动查询 | 是 | 否 |
| `candidate` | 厂商有记录，身份/接口/协议至少一项未闭环 | 否 | 否；只做诊断 |
| `transport` | 这条记录是共用 dongle，不是型号 | 只作为通道 | 按通道能力和接口确认 |
| `alias` | 同硬件不同型号/地区/包装名 | 跟随主记录 | 跟随主记录 |
| `unsupported` | 已确认没有只读电量通道，或官方也不提供 | 否 | 否 |
| `unmapped` | 校验失败，不允许提交 | 否 | 否 |

`candidate` 不是“以后再说”的垃圾桶：每条 candidate 必须写清缺的是身份、接口、协议还是证据。

## 4. 目标架构

### 4.1 四层分离

```text
┌──────────────────────────────────────────────────────────────┐
│ 1. 厂商账本（只读，不参与运行时认领）                          │
│    official records / productKey / 官方协议族 / 官方电量字段    │
│    每条记录有 coverage 状态、runtimeRef、证据指针                │
└──────────────────────────────┬───────────────────────────────┘
                               │ 导入、比对、生成覆盖报告
┌──────────────────────────────▼───────────────────────────────┐
│ 2. 运行目录（现有 schema，不改协议语义）                        │
│    devices[]：本体 VID/PID + 接口 + 协议 + 能力                 │
│    transports[]：共用 dongle 的角色 + 协议 + 通道能力            │
└──────────────────────────────┬───────────────────────────────┘
                               │ 精确匹配
┌──────────────────────────────▼───────────────────────────────┐
│ 3. 发现策略（品牌级）                                          │
│    CatalogOnly / SelfDescribing / DynamicIdentity               │
└──────────────────────────────┬───────────────────────────────┘
                               │ 能力 + 运行时门控
┌──────────────────────────────▼───────────────────────────────┐
│ 4. 证据与覆盖报告                                              │
│    S1/S2/S3 证据、零写入测试、覆盖脚本、发布检查                │
└──────────────────────────────────────────────────────────────┘
```

### 4.2 厂商账本放哪

不把 97 条厂商记录硬塞进协议 JSON，也不改 `devices[]` / `transports[]` 的字段。推荐两种等价放法：

- **新品牌**：`docs/hardware/reference/<brand>-official.json`，只读研究数据；
- **已有先例**：像北通一样在品牌 catalog 顶层放 `officialDevices[]`，但运行时加载器**明确忽略**它。

两种放法都由同一个校验脚本读取。关键是：

- 厂商账本不参与 `Resolve` / `Probe` / `CapabilitiesOf`；
- 运行时目录仍然只有 `devices[]` / `transports[]`；
- 只有证据闭环后，才把条目按现有 schema 加进运行目录；
- 不在协议规格里增加“官方型号”字段。

| 数据层 | 允许新增的字段 | 不允许改的字段 |
|---|---|---|
| 厂商账本（独立 JSON / `officialDevices[]`） | 官方 productKey、身份、覆盖状态、证据指针 | 不参与运行时认领，不写进协议帧 |
| `devices[]` / `transports[]` | 只用现有 schema 的 `vid/pid/model/protocol/capabilities/role/note` 等字段；共享 PID 可用 `productContains` 做显式身份条件 | 不新增协议字段、不把官方型号当运行时协议 |
| `specs/*.protocols.json` | 只在有协议证据时改帧数据 | 不为了目录缺口改帧偏移、命令码、校验、握手 |

### 4.3 厂商账本最小结构

```json
{
  "schemaVersion": 1,
  "brand": "MCHOSE",
  "source": {
    "product": "M HUB WEB",
    "version": "2026-11-07",
    "sha256": "待补",
    "capturedAt": "2026-11-07",
    "files": ["main-CRYCuU75.js", "configCenter/custom/cardList.json"]
  },
  "runtimeCatalog": "src/VigilWatt.Core/Plugins/Mchose/mchose-catalog.json",
  "records": [
    {
      "officialKey": "MCHOSE K7 Ultra$$$14391$$$4097",
      "model": "K7 Ultra",
      "kind": "mouse",
      "identities": [
        { "vid": "0x3837", "pid": "0x1001", "role": "unknown" }
      ],
      "officialProtocolFamily": null,
      "coverage": "candidate",
      "runtimeRef": null,
      "evidence": ["E1"],
      "notes": "只在 productKey 示例中出现；USB 角色、HID 接口、电量帧均未闭环"
    }
  ]
}
```

约束：

- `officialKey` 全局唯一；同一硬件多个 productKey 用 `aliasOf` 指向主记录。
- `identities[].role` 只能是 `body`、`dongle`、`wired`、`wireless`、`unknown`；未知就写 `unknown`，不要猜。
- `officialProtocolFamily` 是厂商自己的族名，不是 VigilWatt 协议名。
- `runtimeRef` 只指向现有 `devices[]` 或 `transports[]` 的键，例如 `device:3837:4028`、`transport:3837:1018`。
- `evidence` 用 S1/S2/S3/S4 或 E0–E4 的既有口径；文档里只保留一种编号，避免双重编号。

### 4.4 发现策略不是一套白名单打天下

| 策略 | 适用品牌 | 身份来源 | 未登记时 | 主动查询 |
|---|---|---|---|---|
| `CatalogOnly` | 迈从、雷柏、北通、VGN 等有厂商目录的品牌 | 精确 VID/PID + 接口指纹 | 不认领；只诊断 | 仅目录能力 `supported` + 接口确认 |
| `SelfDescribing` | 罗技 HID++ / Centurion | Root.Ping + feature discovery / 设备自报 | 可以只读探测身份与能力，但不写未知配置 | 仅已发现且已验证的只读 feature |
| `DynamicIdentity` | ATK、GameSir 等 PID 不可穷举/会变的硬件 | 协议自报、产品串、接口规则、槽位 | 按明确规则识别；规则不命中不认领 | 仅规则命中 + 证据 + 能力支持 |

这不是“对某些品牌放宽”，而是承认硬件事实：

- 迈从的 dongle PID 被多型号共用，必须靠 `0x0900` 自报；
- 罗技 HID++ 本来就是能力自描述，PID 白名单反而不完整；
- ATK / GameSir 的本体 PID 不可靠，动态识别是硬件事实；
- 但三种策略都必须遵守同一条底线：**未知身份不写，未验证能力不写。**

### 4.5 认领管线

```text
枚举 HID 接口
  ↓
品牌是否匹配？否 → 忽略
  ↓ 是
按品牌策略取身份：
  CatalogOnly     → 精确 VID/PID + 接口指纹
  SelfDescribing  → Ping / feature discovery / 自报身份
  DynamicIdentity → 明确身份规则
  ↓
身份是否确认？否 → 只记录诊断，不认领
  ↓ 是
目录/策略给出协议与能力
  ↓
batteryRead == supported 且接口确认？否 → passive / candidate，零写入
  ↓ 是
插件开关 + 运行时熔断 + 能力门控
  ↓
允许主动查询
```

关键点：

- “目录命中”只解决身份，不等于允许写；
- “能力 supported”只解决写权限，不等于接口一定对；
- “接口指纹命中”只解决通道，不等于型号已确认；
- 三个条件必须同时成立。

### 4.6 主动查询门控矩阵

| 目录命中 | 接口匹配 | 能力 | 允许主动查询 | UI |
|---|---|---|---|---|
| 是 | 是 | `supported` | 是 | 正常读数 |
| 是 | 是 | `unverified` | 否 | 可显示“未获取”，不伪造 0% |
| 是 | 否 | 任意 | 否 | 不认领该接口 |
| 否，但策略自描述 | 能力已发现且已验证 | `supported` | 是 | 正常读数，来源标协议 |
| 否，动态身份规则命中 | 规则确认 | `supported` | 是 | 正常读数，来源标自报 |
| 否，未知 | 任意 | 任意 | 否 | 只诊断，不认领 |

### 4.7 证据等级

沿用项目现有的 S1–S4 口径：

| 等级 | 含义 | 能做什么 |
|---|---|---|
| S1 | 维护者本机真机读数，文档有原始值/日志 | 可把对应能力升为 `supported` |
| S2 | 贡献者真机读数或真实录制帧，文档可追溯 | 可把对应能力升为 `supported` |
| S3 | 厂商官方客户端完整实现，维护者可核对版本/路径 | 可升 `supported`；需记录官方来源与版本 |
| S4 | 单测合成帧、公开逆向资料、官方规格/理论、只有代码实现 | 只能做实现/离线测试，不能单独升 `supported` |

厂商账本可以借鉴 mchose-battery 的 E0–E4 推进方式，但项目内只保留一套编号；建议在账本里写 `evidenceLevel: S1..S4`，在说明里写“厂商资料 / 真机 / 录制帧”。

## 5. 迈从方案

### 5.1 K7 Ultra：官方实现作证据，真机只做复测

官方 JS 足以确定帧和字段，所以实现与能力声明分开推进：

**轨 A：实现（已完成）**

- `MchoseK7UltraCodec` / `specs/mchose-k7-ultra.protocols.json`：查询、反码回包、字段与码表；
- `MchoseK7UltraProtocol`：Feature 写入一次 + 通知/Feature 轮询读回；
- `MchosePlugin` 的 K7 Ultra 族：四个身份精确认领，A5 族同样在主插件内分流；
- 目录条目 `batteryRead = supported`，主动查询按精确接口放行；
- 单测覆盖帧构造、字段解析、身份判据、零写入。

**轨 B：真机复测（不作为启用门槛）**

- 插上 K7 Ultra，确认 `3837:1001` / `4150` 或 `5253:1021` 的实际接口；`5253:1020`
  还需确认产品串，避免与 A7 V2 Pro+/Ultra+ 混淆；
- 用官方 M HUB 读数对照 VigilWatt 的 `0x11/0x06` 读数（电量、充电、连接方式）；
- 官方客户端完整实现已作为 S3 支持证据；真机读数只用于回归，不改变
  `support-matrix.md` 的“官方实现支持（待真机复测）”状态；
- 仍不恢复未知接口试探测。

官方代码已确认、不需要真机再猜的：

- 接口页：`newMouseFilters` / `ryMouseFilters` 的 `0xFF01` / `0xFF0B`；
- 查询：`readCommandEntrance("0x11 0x06")` 的 `0x11` + `F9 FF×19`、600ms、最多 6 次读回匹配；
- 字段：`mouseDeviceReadParser` 的 VID/PID/FW/connectMode/connectStatus/battery/charge；
- 未连接：`readState` 的 `pid==0` 或 `batteryLevel<=0`；`chargeStatus` 未知值不丢整帧；
- 连接映射：`resolveHomeCardConnectionMode` 的 `0=wired / 1=2.4G`；
- 充电映射：`resolveBatteryIcon` 显式用 `chargeStatus===1` 表示充电中；`2=full` 沿用
  迈从 0x4D 的既有枚举。

真机/Windows 只剩这些：

1. 实际 `FeatureReportLength`，以及哪条 collection 承载 report `0x11`；
2. 设备是否接入并唤醒；
3. 一次读数与官方 M HUB 对照（电量、充电、连接）；
4. 如果旧版能认，旧版日志里的 `proto=`、`usage=`、`in/out=` 和原始帧（可选）。

零写入采集命令：

```powershell
python scripts/probe-hid-caps.py 3837
python scripts/probe-hid-caps.py 5253
python scripts/probe-vendor-passive.py 3837 10
python scripts/probe-vendor-passive.py 5253 10
python scripts/probe-mchose-k7-ultra.py          # 只列候选接口
python scripts/probe-mchose-k7-ultra.py --yes    # 确认后发一条官方只读查询
```

前四个脚本只枚举/被动收帧；最后一个只在 `--yes` 后发一条官方 `0x11/0x06` 只读查询。
目录条目已按官方实现标 `supported`；真机读数只做回归，不再改能力状态。

### 5.2 K7 Ultra 判定树

```text
插上 K7 Ultra，唤醒
├─ 系统是否枚举到 3837:1001 / 4150 或 5253:1021（5253:1020 需产品串确认）？
│  ├─ 否 → 先查 PnP / 连接方式；不要改协议
│  └─ 是 → 看 Feature 集合
├─ 是否有 usagePage 0xFF01/0xFF0B、Feature ≥21 的接口？
│  ├─ 是 → 发 0x11/0x06 是否有 11 F9 回包？
│  │  ├─ 是 → 解析官方字段；batteryRead 已按官方实现标 supported
│  │  └─ 否 → 记录失败/熔断，不换命令、不扫 report ID
│  └─ 否 → 不要套 0x4D / WriteOutput；继续找正确接口
├─ 回包自报 PID 是否非 0？
│  ├─ 是 → 用自报身份记录；型号仍以精确 USB 身份为准
│  └─ 否 → 视为未连接；不要猜 K7 V2 / K7 Ultra
└─ 只有 dongle、没有本体身份？
   → 登记为 transport；型号等 0x11/0x06 或产品串
```

### 5.3 97 条厂商记录怎么记账

账本一行对应一个厂商记录，不按 VID/PID 去重。建议列：

| 列 | 说明 |
|---|---|
| `officialKey` | 厂商原始 productKey / 型号键 |
| `model` | 厂商显示名，保留原文 |
| `kind` | keyboard / mouse / headset / speaker / dock |
| `identities` | 本体、dongle、有线、无线；角色未知写 `unknown` |
| `officialProtocolFamily` | 厂商 driver / 家族名，不翻译成 VigilWatt 协议名 |
| `coverage` | `runtime-active` / `runtime-passive` / `candidate` / `transport` / `alias` / `unsupported` |
| `runtimeRef` | `device:VID:PID` 或 `transport:VID:PID`；candidate 为空 |
| `evidenceLevel` | S1–S4；candidate 至少写缺什么 |
| `notes` | 为什么是这个状态，下一步缺哪条证据 |

首轮不要追求“全部 runtime-active”。首轮只追求：

1. 当前 99 条（历史口径 97 条）全部有 `coverage`；
2. 每条 `runtimeRef` 能指向真实目录条目，或明确为空；
3. 每条 `unsupported` 有“为什么没有只读电量通道”的证据；
4. 每条 `alias` 指向主记录；
5. `unmapped = 0`。

预计会看到三类结果：

- **键盘 / 鼠标**：一部分已有运行条目，可直接映射；一部分是共用 dongle，应标 `transport`；一部分是旧型号/新固件，标 `candidate`。
- **耳机 / 音箱**：26 条里只有 V9 Pro、X9 有 HID 查询证据；其余要么 `candidate`，要么 `unsupported`（音频驱动/APO，无 HID 电量）。不要为了凑数给所有耳机写 HID 查询。
- **K7 Ultra**：已按精确 `device` 身份进目录（`protocol=mchose-k7-ultra`；`5253:1020`
  需产品串确认），官方实现证据下为 `runtime-active`；真机复测不改协议族。

### 5.4 删除兜底的顺序

不能先删兜底再补目录，否则会制造更多 K7 Ultra。顺序必须是：

1. 建当前 99 条账本（历史口径 97 条）；
2. 给所有当前依赖兜底才能认的设备补精确条目或明确标 `candidate`；
3. 加“已知但未验证”的被动识别路径；
4. 补零写入测试；
5. 删除 `MchoseInterfaceClassifier` 的 `>= 60 → MouseV2` 兜底；
6. 删除 `MchosePlugin.Probe` 末尾对未知路径的 `Try0x4D`；
7. 把 `MouseV2` 分支改成只处理目录明确登记为 `mouse-v2` 的条目；
8. 更新测试中“未收录 PID → MouseV2”的期望。

注意：**删除的是“未知接口试 0x4D”，不是删除已登记的 0x4D 协议。**
K7 Ultra 已确认走 Feature `0x11/0x06`，不参与 `0x4D` 分支；其它未知接口仍然只能按精确目录 +
接口 + 证据接入，不能“先写一帧试试”。

具体代码锚点：

- `src/VigilWatt.Core/Plugins/Mchose/MchoseInterfaceClassifier.cs`：`Classify` 末尾的 `outputLength >= 60 && inputLength >= 60`；
- `src/VigilWatt.Core/Plugins/Mchose/MchosePlugin.cs`：`Probe` 的 `MouseV2` 分支、末尾 `Try0x4D`、`TryKnownProtocol`；
- `src/VigilWatt.Core/Plugins/Mchose/MchoseActiveQueryPolicy.cs`：设备分支要补接口确认，不能只看 VID/PID + 能力；
- `src/tests/VigilWatt.Core.Tests/MchoseInterfaceClassifierTests.cs`：把 `0x3837:4099 → MouseV2` 改为 `None` 或明确的 candidate 期望；
- `src/tests/VigilWatt.Core.Tests/MchoseProbeZeroWriteTests.cs`：补未登记 PID、同 SN 重复接口、已知但 `unverified` 的零写入用例。

### 5.5 迈从验收标准

**账本**

- 当前 99 条记录全部有状态（历史口径 97 条）；
- `unmapped = 0`；
- 每条 `runtime-active` / `runtime-passive` 的 `runtimeRef` 存在；
- 每条 `supported` 有 S1/S2/S3 证据；
- 每条 `unsupported` 有原因。

**K7 Ultra**

- 同 SN 的设备列表只出现一条，名称是 K7 Ultra，不是 K7 V2；
- 如果只到被动/候选，电量显示“未获取”，不显示 0%；
- 如果到 `runtime-active`，读数与官方 M HUB 同一时刻一致（允许官方档位取整差异，但必须记录）；
- 未验证前，未知接口写入次数为 0；
- 休眠/唤醒后能恢复，不产生重复行。

**兜底删除**

- 未登记 PID 不认领；
- 同 SN 的重复接口只保留一行；`0xFF01` / `0xFF0B` 都是官方 filters 登记页，不预判旁路；
- 旧版依赖兜底的型号都有明确状态；
- 现有 G87 / G87 V2 / G75 Pro / V9 Pro / X9 / G3 V2 回归用例全绿。

## 6. 跨品牌推广

### 6.1 现状矩阵

| 品牌 | 厂商记录 / 运行覆盖 | 当前策略 | 主要问题 | 下一步 |
|---|---|---|---|---|
| 迈从 | 当前 99 条合并账本（历史口径 97 条）；67 `devices[]` + 10 `transports[]` | 目录 + 形态兜底 | K7 Ultra 已按官方实现标 `supported`；其余 candidate 待清理；未知接口仍试 0x4D | K7 Ultra 真机复测；清理 candidate；再删兜底 |
| 雷柏 | 195 个 VID:PID / 109 台；12 套协议族；覆盖 98/109 台 | 目录优先 + 形态兜底 | 11 台未实现；未登记 PID 仍可能按形态匹配 | 建官方账本；11 台标 `candidate` 或 `unsupported`；候选/被动路径完成后再开严格目录 |
| 北通 | 110 条 `devices[]`；66 条 `officialDevices[]` / 118 条身份 | 目录 + `BatteryReadVerified` | 6 个官方 PID / 8 条身份未进运行目录；引擎仍有形态兜底 | 保留 `officialDevices`；逐条标未接入原因；候选/被动路径完成后再开严格目录 |
| VGN | Issue #125：18 类官方协议 + 1 条项目例外 / 155 条官方设备表；3 类运行态 | 精确指纹 + 官方账本 | 151 条 candidate；14 类协议 candidate、2 类 SDK-only | 保留 `vgn-official.json` / `vgn-protocols.json`；逐类补协议、接口与证据 |
| 罗技 | HID++ feature discovery；无 PID 白名单 | SelfDescribing | 接收器 PID 不是本体；槽位/型号/能力需要分开；`WritesAllowed=null` 需默认拒绝 | 按“接收器 + 槽位 + 自报型号”做能力账本；补 feature 覆盖测试 |
| ATK / GameSir | 本体 PID 不可穷举或会变 | DynamicIdentity | 动态识别容易被当成万能兜底 | 明确身份规则；未命中零写入；按规则建账本 |

判定结论：

- **迈从、VGN**：资料盘点有，运行覆盖不全，属于本方案要修的主要对象；
- **雷柏、北通**：目录覆盖较好，但仍保留“未登记 PID 按形态匹配”的兜底，属于口径和严格模式问题；
- **罗技**：不是“偷懒不做 PID 表”，而是 HID++ 本身自描述；要补的是逻辑设备/槽位/feature 证据，不是硬造 155 条 PID；
- **ATK / GameSir**：动态身份是硬件事实，不是兜底借口；必须把规则写死并证明未命中零写入。

### 6.2 共用 PID / 多型号陷阱

这些不是“可以按 VID 泛化”的理由，而是必须精确匹配的理由：

| 指纹 | 涉及型号 | 必须的区分键 |
|---|---|---|
| `3554:FA09` | 迈从 G75 Pro、狼蛛 F99、凌豹 K98 | 会话 ACK 型号码 / 产品串 |
| `05AC:024F` | 高斯 GS3104T-Pro、狼蛛 F108 Pro | 产品串 / 型号 |
| `3837:3033` | G75 V2 / G87 V2 / K87S / K99 V3 | 产品串或型号命令；不能按 dongle PID 反推 |
| `3837:1014/1016/1018/101C/101D` | 迈从多款鼠标 | `0x0900` 自报本体 VID/PID |
| `A8A5:2255` | 迈从 G7、K-snake X11 | 产品串 + 帧头 |
| `093A:522C` | Incott G23/G24/G29 等 PixArt 公版段 | `0x8F` 型号码 |
| `3554:F503` / `3554:F58E` | VGN F1 Pro / VXE R1SE+ | 精确 PID + usage + 长度 |
| `373B` ATK 接收器族 | 多型号 | 接收器 + 本体配对关系 |

### 6.3 各品牌落地要点

**雷柏**

- 先把 `rapoo-catalog.json` 的 195 个 VID:PID 与 109 台型号关系做成账本；
- 已覆盖 98/109 台的结论保留，但剩余 11 台要有 `candidate` / `unsupported` 的明确原因；
- `ProtocolEngine.Resolve` 已有 `AllowShapeFallback`；Rapoo/Betop 暂未启用，先保留现有兜底；
- 雷柏纯被动、零写入，风险低，是“严格目录模式”的第一个候选试点。
- 未收录 PID 当前仍由 `status-report7` 形态兜底；`RapooCandidateTests` 锁住这条路径，候选/被动路径前不能启用严格目录。

**北通**

- `officialDevices[]` 已经是正确方向，继续保留为只读层；
- 6 个官方 PID / 8 条身份未进运行目录是事实，不是 bug；账本要写清“官方注册但未接入”；
- `BatteryReadVerified` 是主动查询门控的参考实现，不要退回只看插件开关；
- Rapoo/Betop 的未登记 PID 形态兜底尚未关闭；严格目录开关和测试已就绪，等候选/被动路径完成后再启用。
- 严格目录启用前必须保留的候选：`20DD:5161`（status15 fallback）和未收录鲲鹏 PID（`0x00FF/0x03/64`）；`BetopCandidateTests` 已锁住。501E/502C 是 passive-only，当前本来就不认领。

**VGN**

- Issue #125 的 155 条官方设备表已导入 `vgn-official.json`，18 类官方协议族 + 1 条项目例外已导入 `vgn-protocols.json`；
- 运行目录只放 F1 V5、F2、V98 Pro 等已有证据的条目；其余 151 条保持 candidate；
- 其余官方型号标 `candidate`，不要批量写 `supported`；
- 每新增一套协议，先补接口指纹、Golden Frame、零写入测试，再接下一批型号。

**罗技**

- 不要把罗技强行改成 PID 白名单；
- `SelfDescribing` 的“全量”是“每个逻辑设备的 feature 覆盖全量”，不是“所有 PID 都列出来”；
- 能力绑定层级是“接收器 + 槽位 + 自报型号”，不是接收器 PID；
- `HidppIO.WritesAllowed == null` 应默认拒绝，而不是默认放行；
- 现有 HID++ 电池级联、DPI、回报率分别独立授权，不能因为电量成功就外推其它能力。

**ATK / GameSir**

- 保留动态识别，但把规则写成显式策略：协议自报、产品串、接口形状、槽位；
- 规则不命中时只诊断，不按“看起来像”认领；
- 账本记录“型号 / 身份规则 / 证据”，而不是伪造 PID 白名单；
- 对每条动态规则补未命中零写入测试。

## 7. 工具与校验

### 7.1 已落地 `scripts/check-vendor-coverage.py`

已落地只读脚本（标准库），输入是 `scripts/vendor-coverage.json` + 各品牌 catalog：

```text
python scripts/check-vendor-coverage.py --brand Mchose
python scripts/check-vendor-coverage.py --all
```

当前版本先检查目录与身份差集；逐能力证据与 `runtimeRef` 校验待账本 schema 定稿后再加：

1. `officialKey` 唯一；
2. `identities` 的 VID/PID 格式合法；
3. `coverage` 是合法枚举；
4. `runtime-active` / `runtime-passive` 的 `runtimeRef` 存在；
5. `runtimeRef` 指向的协议、接口、能力与账本一致；
6. 每条 `supported` 能力有 S1/S2/S3 证据；
7. 每条 `unsupported` 有原因；
8. 每条 `alias` 指向存在的主记录；
9. 每个运行时 `devices[]` / `transports[]` 条目有来源（厂商记录、历史例外或策略）；
10. 重复 VID/PID、重复 officialKey、未知字段全部报错；
11. 文档里的计数与 JSON 计算结果一致；
12. 输出 `official / accounted / runtime / transports / active / passive / candidate / unsupported / unmapped` 汇总。

默认只报告；`--strict` 对未归属身份、缺证据、重复键和 BLOCKED 品牌返回 1。当前 Rapoo/Betop/Mchose/VGN 的覆盖账本均可通过 `--strict`；Mchose 38 条、VGN 151 条仍是 candidate。

### 7.2 导入脚本

不要写一个“万能厂商导入器”。每个厂商的官方数据格式不同，建议：

- `scripts/import-mchose-official.py`：解析 `cardList.json` 与 productKey；`build-mchose-ledger.py` 再合并文档表、运行目录与能力证据；
- `scripts/import-vgn-official.py`：解析 Issue #125 的 `_device_table.txt`，生成 155 条 `vgn-official.json`；
- 北通继续用现有 `officialDevices[]` 和 `betop-official-client.devices.json`；
- 雷柏先复用 `rapoo-catalog.json`，补 `source` / `coverage` 元数据。

导入脚本只生成账本，不直接改运行目录；运行目录的变更必须经过人工审查和测试。

### 7.3 报告

每品牌生成一份只读覆盖报告，建议放在 `docs/hardware/reference/<brand>-coverage.md`：

- 厂商源版本 / SHA256 / 抓取日期；
- 厂商记录总数；
- 各状态数量；
- 与上一版的差异（新增、删除、改名、身份变化）；
- `unmapped` 列表；
- `supportedWithoutEvidence` 列表；
- 指向 `support-matrix.md` 的设备状态。

报告是“账本”，不是第二份支持矩阵；设备验证状态仍只在 `docs/hardware/support-matrix.md` 维护。

### 7.4 发布门禁

发布前至少满足：

- 已建账本品牌：`python scripts/check-vendor-coverage.py --brand <Brand> --strict` 退出码 0；
- 当前 Rapoo/Betop/Mchose/VGN 均已通过 `--all --strict`（未接入身份均已记 candidate）；发布门禁可开始使用；
- 目标品牌 `unmapped = 0`；
- 新增 `supported` 都有 S1/S2/S3 证据；
- 未知接口零写入测试全绿；
- 文档里的“全量”字样与实际账本一致；
- 没有把 `candidate` 写成“已支持”。

## 8. 实施阶段

| 阶段 | 范围 | 交付物 | 退出标准 |
|---|---|---|---|
| P0 证据冻结 | 迈从 K7 Ultra | 官方 JS 帧定义、接口清单、真机读数对照 | 帧与字段已确认（`0x11/0x06`）；官方实现作为 S3 证据，真机复测待做 |
| P1 账本 | 迈从当前 99 条（历史口径 97 条） | `mchose-official-ledger.json` + 覆盖报告 + 校验脚本 | 99 条全部有状态，`unmapped=0` |
| P2 迈从修复 | K7 Ultra + 现有迈从型号 | 精确运行条目、Feature 插件、零写入测试 | K7 Ultra 帧已实现并标 `supported`；真机复测；未知接口零写；现有型号无回归 |
| P3 删兜底 | 迈从 | 删除 `MouseV2 >= 60`、未知 `Try0x4D` | 未登记 PID 不认领；测试全部改为严格期望 |
| P4 跨品牌 | 雷柏、北通、VGN | 各自账本、严格模式、VGN 官方目录 | 每个品牌 `unmapped=0`；不再用形态兜底掩盖目录缺口 |
| P5 自描述/动态 | 罗技、ATK、GameSir | 策略文档、能力账本、零写入测试 | 不按 PID 泛化；未知能力不写；逻辑设备身份可追溯 |

建议顺序：**P0/P1/P2 先做完再删兜底**。不要为了赶一个版本把 P3 提前。

## 9. 测试矩阵

| 测试 | 目的 | 期望 |
|---|---|---|
| 账本唯一性 | officialKey / VID:PID 不重复 | 重复即失败 |
| 账本覆盖 | 每条厂商记录有状态 | `unmapped=0` |
| 运行来源 | 每个运行条目有来源 | 无来源即失败 |
| 能力证据 | `supported` 能追到 S1/S2/S3 | 无证据即失败；S3 必须是官方完整实现 |
| K7 Ultra 精确接口 | 只认 K7 Ultra 的正确接口 | 认领一次，不合并 K7 V2 |
| K7 Ultra 重复接口 | 同 SN 的 `0xFF01` / `0xFF0B` | 归一到同一设备 ID，只保留一行；两页都是官方 filters 登记页，不预判旁路 |
| K7 Ultra Feature 帧 | 官方 `11 06` / `11 F9` 字段 | 电量/充电/连接正确；回显与越界值丢弃 |
| 未登记 PID | 不在目录的迈从 PID | 不认领、不写 |
| 已知但 unverified | 目录有、能力未验（K7 Ultra 已按官方实现升 supported） | 不主动写；被动帧仍可解析 |
| 共用 dongle | 1018 等通道 | 不按 dongle PID 反推型号 |
| 严格目录开关 | 未收录 PID | 关闭时不认领；当前 Rapoo/Betop 仍默认保留兜底，候选路径后再启用 |
| VGN 官方目录 | 155 个 VID-PID 导入 | 只给有证据的条目 `supported` |
| 罗技 feature | 未知 feature / 空 feature | 不写；能力保持 unverified |
| 动态身份 | ATK/GameSir 规则不命中 | 不认领、不写 |
| 协议回归 | 现有 Golden Frame | 不改帧语义，全部通过 |

测试命令由维护者在自己的终端执行；AI 不自行构建或跑测试。典型命令：

```powershell
dotnet test src/tests/VigilWatt.Core.Tests --no-build --filter "FullyQualifiedName~Mchose"
dotnet test src/tests/VigilWatt.Core.Tests --no-build --filter "FullyQualifiedName~Rapoo"
dotnet test src/tests/VigilWatt.Core.Tests --no-build --filter "FullyQualifiedName~Betop"
dotnet test src/tests/VigilWatt.Core.Tests --no-build --filter "FullyQualifiedName~Vgn"
```

## 10. 验收标准

### 10.1 迈从

- K7 Ultra 四个身份有精确运行条目，分类器、Feature 帧与零写入测试已落；
- `batteryRead` 已按官方实现标 `supported`；真机读数与官方一致作为复测；
- 当前 99 条厂商记录全部有状态（历史口径 97 条）；
- 未知接口零写入；
- 删除兜底后，现有迈从型号无回归。

### 10.2 其他品牌

- 雷柏：11 台未实现型号有明确状态；未登记 PID 不再按形态认领；
- 北通：6 个未接入官方 PID / 8 条身份有明确状态；主动查询仍由能力门控；
- VGN：155 个 VID-PID 有官方账本；只有有足够证据的型号 `supported`；
- 罗技：逻辑设备 / 槽位 / feature 三层身份清楚；未知 feature 不写；
- ATK / GameSir：动态身份规则可追溯，规则不命中零写入。

### 10.3 文档

- 不再出现没有账本支撑的“全量”；
- `support-matrix.md` 仍是唯一设备状态表；
- 每个品牌报告能指向源版本、SHA256、差异和未闭环项；
- 文档检查脚本通过；`check-vendor-coverage.py --all --strict` 已通过；Mchose K7 Ultra 官方实现支持，真机复测待做。

## 11. 风险与回滚

| 风险 | 影响 | 缓解 |
|---|---|---|
| 先删兜底再补目录 | 更多设备消失 | 严格按 P1→P2→P3 顺序 |
| 把 candidate 塞进 `devices[]` | 目录优先直接认领，顶掉真实型号 | candidate 只进厂商账本；运行目录只放已确认条目 |
| 把 transport 能力当型号能力 | 同 dongle 多型号误报支持 | 能力按型号/接口声明；通道能力单独标注 |
| 官方数据过期 | 新型号/改版漏掉 | 记录版本、SHA256、抓取日期；发布前重跑差异 |
| 严格模式误伤旧设备 | 短期识别率下降 | 保留 candidate/passive 诊断；按品牌分批切换 |
| 动态身份被当成万能兜底 | 误认、误写 | 规则显式、未命中零写入、测试钉死 |
| 用户把“未获取”当成 0% | 误解 | UI 明确“未获取”，不伪造数值 |

回滚原则：

- 协议帧和目录 schema 不变，回滚只回滚运行条目的认领开关，不靠恢复未知写入兜底；
- 任何严格模式都按品牌开关，不做全局一刀切；
- 出现误认时先停该品牌的主动查询，保留被动读取和诊断。

## 12. 决策与非目标

### 12.1 已定决策

1. **不恢复 `MouseV2 >= 60` 和未知接口 `0x4D` 试探测。**
2. **不改协议帧、命令码、校验、握手顺序。**
3. **不新增 `devices[]` / `transports[]` 的协议字段。**
4. **厂商账本只读，不参与运行时认领。**
5. **官方客户端完整实现可作为 S3 支持证据（维护者裁定）；单测合成帧、公开逆向资料和理论规格仍不能单独升 `supported`。**
6. **先补账本，再删兜底。**
7. **`supported` 接受 S1/S2 真机证据，或维护者明确认可的 S3 官方完整实现。**
8. **不同品牌用不同发现策略，不强行套 PID 白名单。**

### 12.2 非目标

- 不追求“97 条全部能读电量”；
- 不为耳机/音箱伪造 HID 电量通道；
- 不把厂商产品名当 USB 身份；
- 不按 VID、系列名、PID 邻近或外观相似合并设备；
- 不把 DPI、回报率、灯光等配置写入纳入本方案；
- 不整段复制 GPL 项目代码；开源项目只作架构和协议资料参考。

## 13. 待闭环问题

1. K7 Ultra 的四个身份在真机上是本体、dongle、有线还是无线？（productKey 已收，角色待接口确认）
2. K7 Ultra 已确认使用 Feature `0x11/0x06`，不是 `0x0900` / `0x4D`；剩余是实际接口形态与真机复测。
3. 迈从合并账本当前 99 条（历史口径 97 条 + 官方新增），K7 Ultra 已按官方实现标 `supported` 并处于 `runtime-active`；下一步真机复测。
4. 26 条耳机/音箱里，哪些确实没有 HID 电量通道，哪些只是尚未逆向？
5. 雷柏剩余 11 台是协议未实现，还是硬件本身无电量通道？
6. 北通 6 个官方 PID / 8 条身份未进运行目录，哪些是主动跳过，哪些是待实现？
7. VGN Issue #125 的官方包许可、版本和原始数据结构是否允许入库？
8. 罗技的槽位/自报型号能否稳定作为能力账本主键？
9. ATK / GameSir 的动态身份规则是否覆盖当前已知型号？
10. `MchoseActiveQueryPolicy` 的设备分支是否要补接口形态校验；`3554:FA09` 这类共用指纹如何做显式例外？

## 14. 参考资料

### 14.1 项目内

- [迈从设备目录与 0x4D 规格](../hardware/reference/mchose-catalog.md)
- [迈从品牌文档](../hardware/brands/mchose.md)
- [设备身份与能力声明规范](device-identity-and-capabilities.md)
- [主动查询安全规范](active-query-safety.md)
- [协议定义与加载规范](protocol-definition-standard.md)
- [通用协议引擎治理路线图](protocol-engine-roadmap.md)
- [主动查询能力覆盖审计](../reviews/2026-11-24-active-query-capability-coverage.md)
- [审查 BACKLOG](../reviews/BACKLOG.md)

### 14.2 开源实现

| 项目 | 可借鉴 | 不照搬 |
|---|---|---|
| [libratbag](https://github.com/libratbag/libratbag) | `.device` 文件用 `DeviceMatch=usb:vid:pid`、`Driver=`、`DeviceType=` 把“设备身份”和“驱动实现”分开 | 配置写入与宏/灯光能力不属于 VigilWatt |
| [Solaar](https://github.com/pwr-Solaar/Solaar) | HID++ feature discovery：先读 Feature Set，再按 feature 发现能力，不依赖完整 PID 白名单 | GPL 代码不复制；罗技专属 feature 语义不搬到别家 |
| [HeadsetControl](https://github.com/Sapd/HeadsetControl) | 明确的设备表 + 能力矩阵 + 测试设备；每个型号逐项声明 battery/charge 能力 | 控制类功能（灯光、EQ、sidetone）不纳入 |
| [OpenRazer](https://github.com/openrazer/openrazer) | VID/PID 设备注册表与按设备能力表的组织方式 | GPL 代码不复制；不引入内核驱动 |
| [mchose-battery](https://github.com/Tensyd/mchose-battery) | E0–E4 证据推进、精确接口匹配、未知设备不探测、单行设备表即承诺 | 它只覆盖少量型号，不能把它的支持范围当迈从全量 |
| [Rapou7/offline-mchose](https://github.com/Rapou7/offline-mchose) | 迈从协议分族与电量命令的逆向资料 | GPL 实现不复制；含配置写入，不能照搬 |

### 14.3 结论

这套方案的核心不是“再补几台设备”，而是把厂商数据、运行认领、能力证据和发布口径拆开：

- 厂商数据负责“不漏记录”；
- 运行目录负责“只认对接口”；
- 发现策略负责“不同硬件用不同识别方式”；
- 证据负责“不把资料当能力”；
- 校验脚本负责“报告不能再写空话”。

迈从先按这套模型落地；雷柏、北通、VGN 复用账本和严格模式；罗技、ATK、GameSir 复用“策略 + 证据 + 零写入”的底线。这样 K7 Ultra 不会靠旧兜底偶然回来，其他厂商也不会再出现“报告说全量、实际只做一点”的缺口。
