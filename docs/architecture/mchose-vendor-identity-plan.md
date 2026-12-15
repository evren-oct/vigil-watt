# 迈从设备身份与协议族适配方案（直接切换版，已定稿）

> 状态：已实施（2026-12-13，A 方案：直接切换）
> 适用范围：VigilWatt 的 MCHOSE 品牌适配；不覆盖其它品牌。
> 目标：收录型号 100% 正确识别；未收录设备明确 Unknown、零写入；后续按协议族补齐。
> 审核重点：身份模型是否足以杜绝误识别；直接切换是否覆盖当前已支持设备；测试是否能独立证明。

## 1. 结论与已锁定决策

### 1.1 已锁定决策

| 项 | 决定 |
|---|---|
| “收录”范围 | 只把有完整 identity + 协议族 + 识别路径的型号放进 runtime catalog；其余留 ledger 标 `candidate` |
| 旧逻辑 | **不保留**；删除 `MouseV2` 宽兜底、按形态/型号的 `Classify` 分支、per-model `IsSupportedInterface` |
| 切换方式 | 直接切到新逻辑；不做 shadow、不做按 family 过渡、不保留运行时 legacy flag |
| 实施顺序 | **A：直接切换**；不采用“先发身份查询、保留旧认领”的两步发布；中间版本也不保留旧认领 |
| 共享 dongle | 只给 transport，不给型号；收到有效 `0x0900` 身份后才给型号 |
| 唯一 transport | 只有厂商数据证明该 PID 不被其它型号共享时，才允许给“接收器级”标签；不得声称本体已识别 |
| 设备睡着/无应答 | 显示官方 HID 产品名；不猜型号；不标能力 |
| 未收录设备 | 只进诊断页/日志；不认领、零写入；后续补协议 |
| 历史 ID/型号 alias | **不做**；保持现有 ID 规则，型号只影响显示 |
| 识别证据 | 官方 cardList + 识别路径即可；`batteryRead` / `chargingRead=supported` 必须有真机证据 |
| G98 V3 / K87 V3 | 2026-12-14 更新：G98 V3 已由 PR #121 真机升 active；K87 V3 仍 candidate，等兄弟机 `0x0900` |
| 连接范围 | 先做 2.4G + 有线 HID；蓝牙后续单独走 BLE 路径 |
| 回滚方式 | 不做运行时 legacy 开关；回滚是发布级（回装上一版） |
| `5253:1020` | 降为 `candidate`；产品串只能作为 `Inferred` 证据，不作为 runtime 识别路径 |

### 1.2 明确不采用

- 不做 shadow 双轨试运行。
- 不做按 family 分批 strict。
- 不做历史 ID/型号 alias 迁移。
- 不接受“共享 dongle PID 直接映射型号”。
- 不接受 per-model codec / per-model `if` 作为长期方案。

### 1.3 关键事实

- 官方 cardList 已抓到 G87 V3 / G98 V3 / K87 V3 的 identities，见
  `docs/hardware/reference/mchose-official-cardList-data.json`。
- cardList 只证明“厂商声明了这些 identity”，不等于设备一定在 `0x0900` 里自报；G98/K87 必须用兄弟机抓包确认。
- `0x1015` 是共享接收器；`0x1017` 可能是 AA55 后重枚举的别名、另一枚举形态或固件分支，**待确认**，先不假定两者并存：

| 型号 | 设备 identity | 共享 transport |
|---|---|---|
| G87 V3 | `0x2029`（priority 1）、`0x202A`（priority 2） | `0x1015`（priority 0；`0x1017` 待确认） |
| G98 V3 | `0x2025`（priority 1）、`0x2026`（priority 2） | `0x1015`（priority 0；`0x1017` 待确认） |
| K87 V3 | `0x2023`（priority 1）、`0x2024`（priority 2） | `0x1015`（priority 0；`0x1017` 待确认） |

- 因此 `0x1015` 单独出现时，无法知道是 G87 V3、G98 V3 还是 K87 V3；必须读 `0x0900` 自报身份。
- PR #121 已在 `3837:1015` 的 `0x0900` 真机读到 92% / charge=0 / connect=2，自报 `0x3837:0x2025` → G98 V3；K87 V3 仍无样本。
- PR #121 同时记录：**不要发 AA55 握手**，它会让 `1015` 重枚举成 `1017`。`0x1017` 可能是重枚举别名、另一枚举形态或固件分支，**未确认前只作为待确认假设**，不得假定它与 `0x1015` 同时存在；在 `0x1015` 上禁止 AA55。
- PR #138 的 `0x1015 → G87 V3` 写法不能泛化到 G98/K87；本方案只收它的 G87 V3 真机帧与 flags=`0x03` 证据，不收代码。
- 当前已支持的迈从设备见 `docs/hardware/support-matrix.md`；直接切换前必须全部进入新 ledger。

## 2. 目标、非目标与硬不变量

### 2.1 目标

1. runtime catalog 里的每个型号都有完整 identity、协议族、识别路径和能力证据状态。
2. 任何 HID 接口都不会被认成错误型号；共享 transport 不会单独产生型号。
3. 未收录设备明确 Unknown，默认零写入，可在诊断页看到并后续补协议。
4. 当前已支持的迈从设备在直接切换后不丢失；切换前用 cutover gate 卡住。
5. 新设备接入以 catalog/spec 数据为主，代码只保留协议族流程和无法数据化的例外。

### 2.2 非目标

- 不保证所有未发布/未收录/固件变体都能识别；这类设备明确 Unknown。
- 不在本方案内合并有线/无线历史，不做历史 alias。
- 不覆盖蓝牙 HID/BLE 路径；蓝牙另开方案。
- 不实现设备配置写入；仍然只读。

### 2.3 硬不变量

1. 共享 transport 的 PID 不得单独产生型号；唯一 transport 只能产生“接收器级”标签，不得声称本体已识别。
2. 未知自报 identity 不得产生型号，只能 `ReportedUnresolved`。
3. `Unknown` / `Ambiguous` 零写入。
4. `Pending` 只允许身份查询，不允许能力声明。
5. 同 VID/PID 的兄弟接口不得被认领。
6. 同一 identity 不得映射到两个型号。
7. 没有 `identificationPath` 的型号不得进入 runtime catalog。
8. 没有真机证据的能力不得标 `supported`。
9. 身份查询必须与能力查询分开授权：`Pending` 只允许 `0x0900` 身份查询，不得顺带发 `0x11/0x06`、0x4D 电量帧。
10. 在 `0x1015` 上禁止 AA55 握手；`0x1017` 未证实前不得当成独立共享 transport，也不得把“重枚举别名”写成事实。

## 3. 现状与问题

### 3.1 当前代码路径

当前 `MchoseInterfaceClassifier.Classify` 同时承担：

- 品牌/VID 白名单；
- 协议族形态路由（KeyboardV1 / 0x4D / Gmouse / V2 / 耳机等）；
- 共用指纹例外（AULA/G75、K7/A5 等）；
- `≥60 字节 → MouseV2` 的宽兜底。

`MchosePlugin.Probe` 再按 `MchoseInterfaceKind` 走不同分支。

已知例外：

- `41E4:2001` 是 G87 V1 的 **dongle**，不是键盘本体；`mchose-catalog.json` 同时有 `devices[]` 与 `transports[]` 条目，切换时按 transport 处理，本体 PID 未登记。
- `3837:201B`（G87 V2）、`3837:100A`（A7 V2 Pro）、`3837:100C`（A5 V2 Ultra）、`3837:4245`（G3 V2）在 `transports[]` 里是接收器通道。注意 `devices[]` 仍以 `3837:100C` 冒充 A5 本体，切换前必须移出 `devices[]` 或明确标 transport；A5 本体 `41E4:1101/1102` 当前未进 `devices[]`。这些不能按 `unique-device-pid` 处理。
- `5253:1020` 当前靠 `productContains: "K7 Ultra"` 认领；产品串不是稳定 identity，已决定降为 `candidate`，不进入 runtime。

### 3.2 为什么 G87 V3 会掉到 MouseV2

按当前 `Classify` 顺序，`3837:1015` / `FF80` / 64/64 / reportId `0x4D`：

1. 不是 V9/X9 耳机；
2. 不是 K7 Ultra / A5；
3. `devices[]` 没有 `0x1015`（它是 transport，不是 device）；
4. 不是 20/20 的 KeyboardV1；
5. 不是 `0x1018` 的精确 0x4D；
6. 通用 0x4D transport 只认 `protocol=mchose-0x4d`，`keyboard-v3` 不匹配；
7. 不是 Gmouse `FF01/0x0010`；
8. 最后落到 `outputLength >= 60 && inputLength >= 60 → MouseV2`。

结果：设备被认成 MouseV2，发 `0x11/0x06` 或等 E2，读不到电量。  
PR #138 文档也写明：flags 用成 K7 的 `0x01`，设备会直接丢帧。

### 3.3 PR #138 的问题

- 只认 `0x1015`，没有解析 `0x0900` 的 `0x3837:0x2029`；
- 把型号写死为 G87 V3，会误报 G98 V3 / K87 V3；
- 重复实现 `Mchose0x4DCodec` 的帧构造/解析；
- VID/PID、接口、偏移、充电码表未进 JSON，违反 `AGENTS.md` §10；
- `FamilyOf` 缺 `KeyboardV3`，现有 `EveryRuntimeCatalogEntryHasKnownFamily` 会红；
- `chargingRead: supported` 与“未实测充电”矛盾。

结论：只收协议证据（帧、flags、校验、字段表、充电码、真机样本），不收代码。

## 4. 数据模型

### 4.1 五张表

| 表 | 主键 | 内容 | 来源 |
|---|---|---|---|
| `models` | `modelId` | 型号、kind、protocol、identificationPath、status、capabilities、evidence | cardList + runtime JS + 真机 |
| `identities` | `(vid,pid,usagePage,usage,inputLength,outputLength,featureLength,reportId)` | priority、identityKind、modelId/transportId | cardList，人工审核 role |
| `transports` | `transportId` | vid/pid、role、sharedBy、protocols、identityCommand | cardList + 抓包 |
| `protocols` | `protocol` | family、implementation、spec、evidence | runtime JS + 文档 |
| `evidence` | `modelId/capability` | level、source、date、owner | 真机/官方/PR |

### 4.2 `identificationPath`

只允许四种：

| 值 | 含义 | 能否立即识别 |
|---|---|---|
| `unique-device-pid` | 本体 PID 唯一 | 能 |
| `reported-identity` | 共享 transport + 设备自报 VID/PID | 收到有效身份后能 |
| `unique-transport-pid` | dongle PID 唯一对应一个型号 | 只能给“接收器级”标签，不能声称本体已识别 |
| 无 | 只能靠产品串/猜测 | 不能收录为 identifiable；产品串只作为 `Inferred` 证据 |

`reported-identity` 的保证边界：

- 设备清醒并回有效 `0x0900` 后，100% 正确；
- 设备睡着/无应答时，`Pending`，显示官方 HID 产品名，不显示型号；
- 如果某型号没有身份命令、又与其他型号共享 PID，则不能进入 runtime catalog。
- `product-string` 不是合法识别路径；`5253:1020` 因此已确认降为 `candidate`，除非另有唯一 identity。
- `unique-transport-pid` 若后续拿到本体 PID，可升级为 `unique-device-pid`；设备 ID 不变（§5.5），不触发历史迁移。
- `unique-transport-pid` 必须先证明该 PID 不被其它型号共享；未证明时按 `Transport`/`Pending`，不显示型号。

### 4.3 `identityKind`

| 值 | 用途 | 约束 |
|---|---|---|
| `device` | 本体 identity | 可以直接给型号 |
| `transport` | dongle/接收器 | 共享时永远不能给型号；唯一时只能给“接收器级”标签，不能声称本体已识别 |
| `accessory` | 底座/旁路 | 不参与电量认领 |
| `unknown` | 未分类 | 不得进入 runtime catalog |

### 4.4 schema 示例

```jsonc
{
  "schemaVersion": 1,
  "models": [
    {
      "id": "mchose:g87-v3",
      "model": "G87 V3",
      "kind": "keyboard",
      "protocol": "keyboard-v3",
      "identificationPath": "reported-identity",
      "status": "active",
      "capabilities": {
        "batteryRead": "supported",
        "chargingRead": "unverified",
        "connectionRead": "unverified"
      }
    }
  ],
  "identities": [
    {
      "vid": "0x3837",
      "pid": "0x2029",
      "usagePage": "0xFF80",
      "usage": "0x0001",
      "priority": 1,
      "kind": "device",
      "modelId": "mchose:g87-v3"
    },
    {
      "vid": "0x3837",
      "pid": "0x1015",
      "usagePage": "0xFF80",
      "usage": "0x0001",
      "priority": 0,
      "kind": "transport",
      "transportId": "mchose:kb-v3-dongle"
    }
  ],
  "transports": [
    {
      "id": "mchose:kb-v3-dongle",
      "vid": "0x3837",
      "pid": "0x1015",
      "role": "dongle-wireless",
      "protocols": ["keyboard-v3"],
      "sharedBy": ["mchose:g87-v3", "mchose:g98-v3", "mchose:k87-v3"],
      "identityCommand": "0x0900"
    }
  ]
}
```

### 4.5 规则

- `kind=device` 才能直接给型号；`kind=transport` 永远不能。
- `priority` 只用于同型号多接口排序，不用于跨型号猜。
- `sharedBy` 有多个型号的 transport 必须走 `0x0900`。
- 没有 `identificationPath` 的 model 只能 `candidate`，不进 runtime。
- 只有 cardList、没有协议/角色证据的型号，留在 ledger 标 `candidate`。

### 4.6 来源优先级

协议冲突时按以下顺序取信：

1. 官方 cardList / 官方 runtime JS；
2. 维护者真机 capture；
3. 贡献者/PR 真机 capture；
4. 合成帧、推断、产品串。

官方数据优先；官方没有覆盖的行为才用真机 capture。两者都没有时标 `candidate`/`Pending`，不把用户/PR 的说法硬编码进 spec 或 golden data。
官方 `coverage` 字段只作为覆盖状态初值，不参与协议事实排序；协议事实以官方 cardList/runtime JS 的接口与字段定义为准。

## 5. 身份解析器

### 5.1 状态

| 状态 | 条件 | 置信度 | 允许查询 | 允许 `supported` | UI |
|---|---|---|---|---|---|
| `ExactModel` | 唯一 device PID | `Exact` | 能力查询 | 是，需证据 | 型号 |
| `Transport` | 唯一 transport PID | `ExactTransport` | 能力查询（仅 transport 级） | 仅 transport 级能力 | 官方型号名 |
| `Transport` | 共享 dongle PID | `Pending` | 只发身份查询 | 否 | 官方 HID 产品名 |
| `SharedFingerprint` | 跨品牌共用指纹 | `Fingerprint` → ACK 后 `Exact`/`Reported` | 只发 ACK 探测 | ACK 前否 | 官方 HID 产品名（ACK 前） |
| `ReportedModel` | 自报 PID 命中目录 | `Reported` | 能力查询 | 是，需证据 | 型号 |
| `ReportedUnresolved` | 自报 PID 不在目录 | `Unknown` | 否 | 否 | 官方 HID 产品名 |
| `Pending` | transport 已认领、身份未回 | `Pending` | 只发身份查询 | 否 | 官方 HID 产品名 |
| `Ambiguous` | 多个候选 | `Ambiguous` | 否 | 否 | 诊断错误项 |
| `Unknown` | 不在目录 | `Unknown` | 否 | 否 | 诊断页/日志 |

### 5.2 算法

```text
Resolve(info):
  1. 若命中 shared fingerprint 规则 → SharedFingerprint
  2. 按 (vid,pid,usagePage,usage,lengths,reportId) 查 identities
  3. 若唯一 device identity → ExactModel
  4. 若 transport identity：
     - sharedBy.Count == 1 → ExactTransport
     - sharedBy.Count > 1 → Pending
  5. 若多个候选 → Ambiguous
  6. 否则 → Unknown

AfterProbe(transport, frame):
  1. 校验 report ID / version / 声明长度 / 命令字；按 Offsets={0,1} 双偏移命中
  2. 解析自报 VID/PID，要求非零
  3. 查 models/identities
  4. 命中 → ReportedModel
  5. 未命中 → ReportedUnresolved
  6. 无有效帧 → Pending
```

0x4D 族**不校验 checksum**：现有 `Mchose0x4DCodec.TryLocate` 只校验 report ID/version/声明长度/命令字，真机校验位可能为 0，官方也不校验。flags/checksum 只有在具体协议族有独立证据要求时才校验，不能写进通用 `AfterProbe`。

`Pending` 的身份查询必须走独立策略：

```text
IdentityQuery(transport):
  1. 品牌开关打开
  2. transport.identityCommand 存在
  3. 通过 probe 冷却
  4. 只发身份命令（当前为 0x0900）
  5. 校验应答后才进入 ReportedModel / ReportedUnresolved
```

身份查询不能用 `batteryRead=supported` 作为唯一放行条件；否则 transport 还没有型号/能力时，身份查询本身会被策略拒绝。

### 5.3 置信度与写入

| 置信度 | 来源 | 是否允许主动查询 | 是否允许标 `supported` |
|---|---|---|---|
| `Exact` | 唯一 device identity | 是，受品牌开关/策略限制 | 是，需能力证据 |
| `ExactTransport` | 唯一 transport identity | 是，仅 transport 级能力 | 仅 transport 级能力，需证据 |
| `Reported` | 共享 transport + 自报身份 | 是，受品牌开关/策略限制 | 是，需能力证据 |
| `Pending` | transport 已认领 | 只允许身份查询 | 否 |
| `Inferred` | 产品串/序列号 | 否 | 否 |
| `Fingerprint` | 共用指纹，ACK 前 | 仅 ACK 探测 | 否 |
| `Unknown` | 无 | 否 | 否 |
| `Ambiguous` | 多个候选 | 否 | 否 |

### 5.4 UI 显示

| 状态 | 显示 |
|---|---|
| `ExactModel` / `ReportedModel` | 官方型号名 |
| `ExactTransport`（唯一 transport） | 官方型号名 |
| `Transport`（共享）/ `Pending` / `SharedFingerprint` | 官方 HID 产品名 |
| `ReportedUnresolved` | 官方 HID 产品名 |
| `Unknown` | 诊断页/日志，不进主列表 |
| `Ambiguous` | 诊断页错误项，不认领 |

`Pending` 与 `ExactTransport` 必须被插件认领并产生设备行；只有非迈从接口、`Unknown`、`Ambiguous` 返回 null。否则用户看不到这条设备行。显示名不加 `迈从 ` 前缀，也不加 `（接收器）` 等自造后缀；状态只进日志/诊断，不替换官方设备名。

### 5.5 历史与设备 ID

- 不做 alias 迁移。
- 保持 `BuildDeviceId` 现有规则（默认路径哈希）；不把 reported identity 写进 ID。
- 型号只影响显示；改型号不产生新设备行。
- 旧历史不改写、不合并；旧记录里如果存了旧名称，保留旧名。
- 设备换 USB 口导致路径哈希变化，是现有行为，不在本方案处理。
- `KnownIdentityByPath` / `KnownProtocolByPath` 必须按 `DevicePath` 失效：设备移除、路径复用、重连换设备时清空；不得把旧身份贴到新设备。
- 身份未定时不得写 `KnownProtocolByPath`；只有 `ExactModel` / `ReportedModel` 才写，身份解析失败不能继续用旧协议走电量查询。该行为要和现有 `PruneKeys` 的清理节拍对齐。

## 6. 协议族与代码边界

### 6.1 协议注册表

| protocol | handler | 说明 |
|---|---|---|
| `keyboard-v1` | KeyboardV1 handler | 20 字节会话 |
| `keyboard-v3` | KeyboardV3 handler | 64 字节 0x4D 变体 |
| `qhw` | Qhw handler | 目录分派/0x4D 兼容路径 |
| `mchose-0x4d` | Mouse4D handler | 0x0900 + 0x4D 帧 |
| `gmouse` | Gmouse handler | 65 字节 AA 30 |
| `cz-block` | CzBlock handler | 55 05 分块读 |
| `mouse-v2` | MouseV2 handler | E2 被动 |
| `mouse-a5` | A5 handler | Feature 反码 |
| `mchose-k7-ultra` | K7 handler | Feature 0x11/0x06 |
| `headset-v9` / `headset-x9` | Headset handlers | 64 字节查询 |
| `shared-fingerprint` | SharedFingerprint handler | AULA/G75 等跨品牌共用指纹，ACK 分流 |

`MchosePlugin` 不再按 kind 写分支，只做：

1. `Resolver.Resolve(info)`；
2. 按 `Resolution.Protocol` 从 registry 取 handler；
3. handler 负责 probe/poll；
4. `Resolution.Model` 负责显示名/能力；显示名只取官方型号或官方 HID 产品名，不加品牌前缀/自造后缀；
5. `Pending` / `ExactTransport` 认领并产生设备行；`Unknown/Ambiguous` 直接返回 null。

### 6.2 共享 0x4D frame codec

`Mchose0x4DFrame` 不是新增一套实现，而是把现有 `Mchose0x4DCodec` 里的通用部分抽出来：

- `Build(command, flags, seq, payload)`
- `TryParseDeviceInfo(frame, flags, ...)`
- `TryParseDeviceIdentity(frame, ...)`
- `LooksLikeReply(frame)`
- `ToConnectionKind(byte)`

`Mchose0x4DCodec` 保留鼠标特定的包装/调用，`MchoseG87V3Codec`（如保留）只做 KeyboardV3 的薄壳；不得复制 `TryLocate`/字段解析。
抽完后 `Mchose0x4DCodec` 只保留鼠标包装，`TryLocate` 改为 `internal`/`private`，只由 `Mchose0x4DFrame` 调用，避免 KeyboardV3 再写一份。

KeyboardV3 只保留：

- **flags 未定**：现有 0x4D 族是 `flags=0x01`；PR #138 的 `0x03` 只是候选，未获官方/真机确认前不写死进 spec 或 golden data；
- 递增 seq；
- 充电码表 `3/4/0/2`；
- `0x0900` 身份/电量/充电/连接。

flags 冲突按 §4.6 处理：官方优先；官方未覆盖则等真机 capture；两者都没有时保持 `candidate`，不把 PR #138 的值固化。

### 6.3 删除/保留清单

**删除：**

- `Classify` 里的 `MouseV2` 宽兜底；
- `MatchesShape` 形态猜测；
- 按 kind/型号的 `Classify` 路由；
- `MchosePlugin.Probe` 的按 kind 旧路由；
- 任何 per-model `IsSupportedInterface`（包括 #138 的 G87 V3 特判）；
- `MchoseK7UltraCodec` 里 `5253:1020` 的 `productContains` 分支；该 PID 已降 `candidate`，代码分支随 catalog 条目一起删；
- MCHOSE 的 `AllowShapeFallback = true`。

**保留（协议族流程，不是型号分支）：**

- KeyboardV1 会话；
- Mouse4D 0x0900；
- Gmouse 查询；
- CzBlock；
- A5 / K7 Feature；
- V9/X9 耳机；
- AULA/G75 共用指纹 ACK 流程。

删除 `MouseV2` 宽兜底后，旧逻辑会认领的旁路/错误接口（例如 G3 V2 的 `FF06/0x0002`，CR-94）必须变成 `Unknown` 且零写入。这是预期行为，不是回归；9.3 必须用 fake handle 覆盖。

## 7. Cutover Gate

### 7.1 当前支持/旧兜底路径（§7.1 表内每一行都必须过 gate）

| 当前支持 | identity | 新协议族 | identityKind / 识别路径 | 备注 |
|---|---|---|---|---|
| G87 键盘 | `41E4:2001` | KeyboardV1 | transport / unique-transport-pid（待证） | 这是 G87 V1 的 dongle；本体 PID 未登记，显示官方型号 `G87`，不声称本体已识别 |
| 通用 2.4G dongle（G87 V2/G75 V2/K87S/K99 V3） | `3837:3033` | CzBlock | transport | 型号不强行识别，显示官方 HID 产品名；若 `0x0900` 自报命中则按 `ReportedModel` 升级，未命中保持 transport 标签 |
| G87 V2 | `3837:201B` | KeyboardV1 | transport / unique-transport-pid（待证） | 接收器通道；本体 PID 未登记，显示官方型号 `G87 V2` |
| A7 V2 Pro | `3837:100A` | MouseV2 | Transport（sharedBy 未知） | 接收器通道；不得按唯一 device/transport 处理 |
| 0x4D 鼠标通道（K7 V2 Ultra+ 等） | `3837:1018` | Mouse4D | transport + `0x0900` | 共享 dongle |
| K7 Ultra | `3837:1001/4150`、`5253:1021` | K7Ultra | unique-device-pid / Feature | 保留 runtime |
| K7 Ultra（`5253:1020`） | `5253:1020` | K7Ultra | product-string / `Inferred` | 已确认降为 `candidate`，不进入 runtime |
| G3 V2 | `3837:4245` | Gmouse | transport / unique-transport-pid（待证） | 接收器通道；本体 PID 未登记，显示官方型号 `G3 V2` |
| A5 V2 Ultra | `3837:100C` | MouseA5 | transport / unique-transport-pid（待证） | `transports[]` 是接收器；显示官方型号 `A5 V2 Ultra`；本体 `41E4:1101/1102` 未进 `devices[]` |
| G75 Pro | `3554:FA09` | KeyboardV1 + ACK | shared fingerprint | 与 AULA F99 Pro 共用 |
| V9 Pro 耳机 | `291D:385D` | HeadsetV9 | unique-device-pid | |
| X9 耳机 | `3837:6045` | HeadsetX9 | unique-device-pid | |

切换前必须清理 catalog 的 device/transport 归属：`41E4:2001`、`3837:100C` 这类接收器 PID 不能继续以 `devices[]` 作为本体型号来源；能读电量不等于本体已识别。

表中 `unique-transport-pid` 仅在 Phase 0 证明该 PID 不被其它型号共享时成立；未证明则按 `Transport`/`Pending`，不显示型号。

### 7.1.1 当前误认领/负向基线

| 项 | identity | 当前行为 | 目标 |
|---|---|---|---|
| G98 V3（当前误认领） | `2025/2026` | `devices[]` 里是 `qhw`，会走 `Claim0x4D` | Phase 0 移出或标 `candidate`；9.4 replay 必须覆盖 |
| K87 V3（当前误认领） | `2023/2024` | `devices[]` 里是 `qhw`，会走 `Claim0x4D` | Phase 0 移出或标 `candidate`；9.4 replay 必须覆盖 |
| G87 V2 / G75 V2 / K87S / K99 V3 本体（当前 `qhw`） | `2019` / `2022` / `200F` / `201F` | `devices[]` 里是 `qhw`，会走 `Claim0x4D` | Phase 0 移出或标 `candidate`；9.4 replay 必须覆盖 |
| 旧兜底旁路/错误接口（G3 V2 `FF06/0x0002`、K7 `0xFF0B` 等） | 同 VID/PID 其它 usage | `MouseV2` / 0x4D 宽兜底可能认领 | 切换后 `Unknown`、零写入；CR-94 同类 |

§7.1.1 是负向基线，不要求 ledger 条目；但必须在 9.3 / 9.4 有对应用例。

### 7.2 新增 V3 型号

| 新型号 | 设备 identity | 共享 transport | 协议族 | 识别路径 | 状态 |
|---|---|---|---|---|---|
| G87 V3 | `2029/202A` | `1015`（`1017` 待确认，不假定并存） | KeyboardV3 | reported-identity | `active`；PR #138 真机 89%，flags=`0x03` |
| G98 V3 | `2025/2026` | `1015`（`1017` 待确认，不假定并存） | KeyboardV3 | reported-identity | `active`；PR #121 真机 92%，flags=`0x01` |
| K87 V3 | `2023/2024` | `1015`（`1017` 待确认，不假定并存） | KeyboardV3 | reported-identity | `candidate`；仍缺兄弟机 `0x0900` 样本 |

catalog 现状：`0x2023/0x2024`、`0x2025/0x2026` 仍以 `qhw` 登记在 `devices[]`；Phase 0 必须移出或标 `candidate`，不能让 Qhw handler 继续认领。

cardList 的 `coverage: candidate` 是官方声明；2026-12-14 已把 PR #138 G87 V3 与 PR #121 G98 V3 的真机帧写入 identities/golden，因此两型号升 `active`，K87 仍 candidate。来源优先级见 §4.6。

### 7.3 Gate 规则

- §7.1 的支持行必须在 `specs/mchose.identities.json` 有 device/transport 条目；旁路/错误接口行只做 negative test，不要求 ledger 条目；
- 每项必须有 protocol family；
- 每项必须有 golden test；
- 共享 transport 单独出型号次数 = 0；
- 未知设备写入次数 = 0；
- 9.4 replay 必须覆盖 §7.1 表内每一行，并全部通过；
- 旧兜底旁路接口（如 G3 V2 `FF06/0x0002`）必须 Unknown、零写入；
- K87 V3 未取得兄弟机证据前保持 `candidate`，不进入 runtime；G87/G98 已由 PR #138/#121 升 active；
- 任何一项缺失，cutover 不通过，先补数据/协议。

## 8. 实施阶段

本节按已确认的 **A 方案（直接切换）** 执行：Phase 0 数据清理 → Phase 1 KeyboardV3 → Phase 2 resolver/registry 直接切换。不采用“先发身份查询、认领逻辑不动”的两步发布；切换前必须完成 replay 与零写入门禁。

### 8.1 Phase 0：基线

- 只读盘点 §7.1 表内每一行 claim；
- 从官方 cardList 生成 `specs/mchose.identities.json` 初稿；
- 标出缺失/无法映射项；
- 清理 catalog 归属：`41E4:2001` / `3837:100C` 从 `devices[]` 移出；G98/K87 的 `2023/2024/2025/2026` 与 G87 V2/G75 V2/K87S/K99 V3 的 `2019/2022/200F/201F` 从 `qhw` 移出或标 `candidate`；`5253:1020` 的 `productContains` 分支/条目列入删除清单；
- 用诊断页录一份当前 §7.1 的 `HidDeviceInfo` 采集包，放 `docs/hardware/reference/captures/`（目前只有墨将包）；
- 交付：Phase 0 基线报告（放 `docs/reviews/`，按日期命名）+ `specs/mchose.identities.json` 初稿 + catalog 清理清单 + MCHOSE capture pack。

### 8.2 Phase 1：KeyboardV3

- JSON `keyboard-v3` spec；
- 共享 0x4D frame codec；
- `0x0900` 身份/电量/充电/连接；
- G87 V3 用 PR #138 capture 升 `active`，G98 V3 用 PR #121 capture 升 `active`；K87 保持 `candidate`；
- K87 真机到货后补 capture 再升级；
- 交付：spec + codec + tests + 真机记录。

### 8.3 Phase 2：Resolver + Registry + 直接切换

- 实现 `MchoseIdentityResolver`；
- 实现 protocol registry；
- `MchosePlugin` 改为 resolver/registry；
- 删除旧 fallback 和按 kind 路由；
- 直接切 strict；未收录设备 Unknown；
- **切换前必须完成 9.4 replay，覆盖 §7.1 表内每一行并全部通过**；
- 切换前必须完成 9.3 的旧兜底旁路接口零写入测试；
- 交付：resolver/registry + cutover 报告。

### 8.4 Phase 3：全量 ledger

- 把 cardList 所有型号映射到 protocol/status；
- 未实现协议的标 `candidate`，不进入 runtime；
- 建立 cardList / official-ledger / runtime catalog 三份数据的对账规则；
- 把 `MchoseA5Codec` 的 VID/PID/reportId 迁入 `mchose.protocols.json`，消除硬编码；
- 后续按 family 补协议，不再加 per-model 代码。

### 8.5 Phase 4：证据/能力/硬化

- 真机矩阵；能力证据；
- fuzz、休眠、热插拔、多设备；
- 验收：0 误识别、0 未知写入、0 回归。

## 9. 测试与验收

### 9.1 Golden identity

从独立 expected 数据生成，不从 runtime ledger 反推：

- 每个 device identity → 必须解析到对应型号；每个 transport identity → 必须解析到 `ExactTransport` 或 `Pending`，不得解析成本体型号；
- `0x1015` 单独 → 不得出型号；
- `0x1015 + 0x2029` → G87 V3；
- `0x1015 + 0x2025` → G98 V3；
- `0x1015 + 0x2023` → K87 V3；
- `0x0900` 应答必须覆盖 `Offsets={0,1}` 两种偏移：带 report ID 前缀和不带前缀都能解析；
- `0x1015` 上禁止 AA55 握手；`0x1017` 只按待确认假设测试，不假定独立并存；
- G98/K87 的 1015 读数未确认具体型号时，必须 `Pending`/`ReportedUnresolved`，不得猜成 G98 或 K87；
- 兄弟接口 → `None`；
- 每个多接口型号至少一条旁路接口 → `None`：G3 V2 `FF06/0x0002`、K7 `0xFF0B` / `0xFF01` 旁路。
- 随机 HID → `Unknown`。

### 9.2 负向测试

- 共享 transport 单独 → `Pending`（不产生型号）；
- 未知自报 PID → `ReportedUnresolved`；
- 旧身份缓存 → 设备移除/路径复用/换设备后不得贴型号；
- 多候选 → `Ambiguous`；
- 截断帧/错声明长度/错命令字 → 不产生读数；checksum 只在有族级证据要求时校验，0x4D 族不校验；
- `0x1015` 上发 AA55 → 禁止；`0x1017` 不得被当成独立共享 transport。

### 9.3 零写入测试

用 fake handle 断言：

- 未收录设备：`WriteOutput` / `SetFeature` 不调用；
- `Pending`：只允许 `0x0900` 身份查询，不得发 `0x11/0x06` / 0x4D 电量帧；
- `Unknown/Ambiguous`：零写入。
- 旧兜底旁路接口（G3 V2 `FF06/0x0002`、K7 旁路页等）：零写入；复用 `MchoseProbeZeroWriteTests` 与 CR-94 用例重写。
- fake handle 必须记录每次写入的字节；`Pending` 断言“写入次数 == 身份查询次数”且 payload 为 `0x0900`，不是只看调用计数。

### 9.4 Replay 验证

输入 = 诊断页导出的采集包 + 手工构造的 `HidDeviceInfo` 表；expected 表放
`src/tests/VigilWatt.Core.Tests/MchoseIdentityGoldenData.json`，与 runtime ledger 分开，由 cardList/真机证据生成。

每条 expected 必须带 `source`：`cardList:<officialKey>` 或 `capture:<包名>`；`check-mchose-identities.py` 拒绝 expected 与 runtime ledger 同源的条目。

用这些输入离线回放：

- §7.1 表内每一行全部解析到预期结果；
- 未知设备全部 Unknown；
- 共享 dongle 三种型号全部正确。

这不是 shadow；不运行旧逻辑，只验证新 resolver 对历史输入的决策。
**该 replay 是 Phase 2 直接切换的前置门禁，不是切换后的补充测试。**

### 9.5 真机矩阵

| 设备 | 必测 |
|---|---|
| G87 V3 | `0x0900` 身份、电量、充电、连接 |
| G98 V3 或 K87 V3 | 至少一台，验证共享 dongle 身份 |
| §7.1 表内每一行代表机 | 至少每类一台 smoke |
| 共享 dongle 0x1015（0x1017 待确认） | 单独 PID 不出型号；加自报 PID 出正确型号；1015 上不发 AA55 |

### 9.6 门禁

- `dotnet build VigilWatt.sln -c Debug`（用户执行）
- `dotnet test src/tests/VigilWatt.Core.Tests --no-build --filter "FullyQualifiedName~Mchose"`（用户执行）
- `python scripts/check-vendor-coverage.py --all --strict`
- `python scripts/check-protocol-hardcode.py --all`
- 新增 `python scripts/check-mchose-identities.py`
- `python scripts/check-doc-links.py`
- `python scripts/check-doc-health.py`
- `python scripts/gen-doc-index.py`（提交前更新 `docs/INDEX.md`）

`check-vendor-coverage.py --all --strict` 当前是 `[PARTIAL]`，不能当“全绿”门禁。MCHOSE 的 cutover 规则是：

- `unmapped <= 23`（Phase 0 记录的基线）；
- 本次变更新增 `unmapped = 0`；
- `extra = 0`；
- runtime 里不得有 `candidate` 协议。

`check-protocol-hardcode.py` 不带 `--all` 时在干净工作区会输出 `passed (0 files)`，不能当门禁；必须用 `--all` 做基线，并记录现有例外。新代码只允许 0 个新增 finding。

### 9.7 验收矩阵

| 要求 | 验证 | 门槛 |
|---|---|---|
| 收录型号全部识别 | golden identity | 100% 通过 |
| 共享 dongle 不误报 | negative tests | transport 单独出型号 = 0 |
| 未知设备零写入 | fake handle | WriteOutput/SetFeature = 0 |
| 当前支持不丢失 | replay + 真机 smoke | §7.1 表内每一行全部通过 |
| 无 per-model 分支 | `check-mchose-identities.py` lint | 0 个按型号 if |
| 协议数据不硬编码 | `check-protocol-hardcode.py --all` | 0 个新增 finding；现有例外登记 |
| 覆盖完整 | MCHOSE coverage 基线 | `unmapped <= 23` 且新增 = 0，`extra = 0` |
| 文档健康 | links/health | 0 错误 |
| `5253:1020` | 已确认 | `candidate`，不进 runtime；product-string 仅 `Inferred` |

## 10. 风险与未决证据

### 10.1 直接切换风险

- 未收录设备会立刻变 Unknown；这是已接受的代价。
- §7.1 表内每一行必须先全部进 ledger；否则切换后会暂时失效。
- 不做运行时 legacy flag；回滚只能回装上一版。
- 诊断页必须显示 resolver 状态（`ExactModel` / `ExactTransport` / `Pending` / `ReportedUnresolved` / `Unknown`）和最近一次身份查询帧；否则用户遇到 Unknown 只能翻日志。

### 10.2 证据缺口（必须用抓包/官方 JS 确认）

1. PR #121 已在 `3837:1015` 的 `0x0900` 读到 92% / charge=0 / connect=2，自报 `0x2025` → G98 V3；K87 V3（`0x2023/0x2024`）仍缺样本；
2. PR #121 观察到 AA55 后 `1015` 重枚举成 `1017`；这是待确认假设（可能是重枚举/另一枚举形态/固件分支），硬约束只保留“禁止在 `1015` 上发 AA55”，不能假定两个 PID 同时存在；
3. G87 V3 有线/2.4G 本体（`0x2029/0x202A`）的 `0x0900` 行为是否与 PR #138 的 `0x1015` 样本一致；
4. `3837:3033` CZ dongle 是否有型号自报；没有则只做 transport；
5. `5253:1020` K7 的产品串条件（已决定只作 `Inferred` 证据，型号保持 `candidate`）；
6. `3554:FA09` AULA/G75 ACK 是否仍可靠；
7. 固件变体是否共享 PID 且不回身份。
8. cardList（31 条）/ official-ledger（99 条）/ runtime catalog（67 条 devices + 10 条 transports）口径不同，Phase 3 前必须定对账规则：cardList 负责 identity 候选，ledger 负责覆盖状态，catalog 只放 runtime 可认领项。
9. `scripts/import-mchose-runtime.py` 的输入必须是厂商 `main-*.js` 的本地只读副本；产物只存提取事实（协议名、字段、命令、码表）与来源 URL/版本/SHA256，不把完整 JS 入库。
10. 本体 PID 缺口：G87 V2 / A7 V2 Pro / A5 V2 Ultra / G3 V2 未登记本体 PID；拿不到就保持 transport 级标签。
11. `MchoseA5Codec` 的 VID/PID/reportId 仍是硬编码；Phase 1 把 A5 纳入 spec 时一并迁移，避免 §10 目标回退。

缺口未确认前，相关型号标 `candidate`/`unverified`，不进入 runtime 或标 `supported`。

### 10.3 法律与来源

- 厂商 JS 只提取事实（identity、字段、命令、码表），不复制实现；
- 不把完整 `main-*.js` 入库；
- 开源项目逐个确认 license；GPL 不直接搬进 MIT 项目；
- 来源、版本、hash、许可证记入 `docs/hardware/sources.md`。
- 提取产物里不得包含官方函数名/变量名，只保留协议事实（identity、字段、命令、码表）。

## 11. 给审核 AI 的检查清单

请重点审：

1. `identityKind=transport` 是否在所有路径上都无法产生本体型号；
2. §7.1 表内每一行是否都有 identity/protocol，cutover 是否会漏；
3. `0x1015`（`0x1017` 待确认，不假定独立并存）是否还有未列出的型号，cardList/ledger/catalog 三份数据是否对得上；
4. `0x0900` 身份响应校验是否足以防止旧缓存/短帧误判：report ID/version/声明长度/命令/双偏移/VID-PID 非零，且不误加 checksum；
5. resolver 是否处理兄弟接口、多接口、有线/无线并存；
6. 直接切换是否缺少回滚/诊断手段；
7. golden tests 是否独立于 runtime ledger，能否真正防误报；
8. 数据/code 边界是否符合 `AGENTS.md` §10 与 `docs/dev/protocol-json.md`；
9. 能力 `supported` 是否都有真机证据；
10. 历史 ID 是否真的不受型号修正影响。
11. `41E4:2001` 是否按 transport 处理、`5253:1020` 是否按已确认的 `candidate` 处理；
12. 身份查询是否与能力查询分离，`Pending` 是否只发 `0x0900`。

## 12. 附录

### 12.1 计划新增/修改文件

- `src/VigilWatt.Core/Plugins/Mchose/specs/mchose.identities.json`（或并入 `mchose-catalog.json`）
- `src/VigilWatt.Core/Plugins/Mchose/mchose-catalog.json`：
  - 移出 `devices[]` 的接收器 PID：`41E4:2001`、`3837:100C`；
  - 移出/标 `candidate`：G98/K87 的 `2023/2024/2025/2026`（当前 `qhw`）；
  - 删除 `5253:1020` 的 `productContains` 条目；
  - 保证同一 PID 不再同时出现在 `devices[]` 与 `transports[]`。
- `src/VigilWatt.Core/Plugins/Mchose/MchoseIdentityResolver.cs`
- `src/VigilWatt.Core/Plugins/Mchose/MchoseProtocolRegistry.cs`
- `src/VigilWatt.Core/Plugins/Mchose/Mchose0x4DFrame.cs`
- `src/VigilWatt.Core/Plugins/Mchose/specs/mchose.protocols.json`
- `scripts/import-mchose-runtime.py`
- 扩展现有 `scripts/build-mchose-ledger.py`（不新增同职责脚本）
- `scripts/check-mchose-identities.py`
- `scripts/check-mchose-identities.py` 必须拒绝：同 PID 双归属、`candidate` 进 runtime、expected/runtime 同源、`Plugins/Mchose/` 下的 per-model `Model ==` / `ProductId ==` 分支
- `src/tests/VigilWatt.Core.Tests/MchoseIdentityResolverTests.cs`
- `src/tests/VigilWatt.Core.Tests/MchoseSharedDongleTests.cs`
- `src/tests/VigilWatt.Core.Tests/MchoseKeyboardV3Tests.cs`
- `src/tests/VigilWatt.Core.Tests/MchoseNoWriteUnknownTests.cs`
- `src/tests/VigilWatt.Core.Tests/MchoseIdentityCacheTests.cs`（`KnownIdentityByPath` / `KnownProtocolByPath` 失效）
- `src/tests/VigilWatt.Core.Tests/MchoseIdentityGoldenData.json`（独立 expected，带 `source`）
- 现有 `MchoseProbeZeroWriteTests.cs`、`MchoseInterfaceClassifierTests.cs` 按新 resolver 重写/补链

### 12.2 相关文档

- `docs/hardware/support-matrix.md`
- `docs/hardware/brands/mchose.md`
- `docs/hardware/reference/mchose-compatibility-matrix.md`
- `docs/hardware/reference/mchose-official-cardList-data.json`
- `docs/hardware/safety.md`
- `docs/dev/vendor-onboarding-process.md`
- `docs/dev/protocol-json.md`
- `docs/architecture/device-identity-and-capabilities.md`
- `docs/architecture/vendor-catalog-coverage.md`
- `docs/architecture/protocol-engine-roadmap.md`
- `AGENTS.md` §10 / §11

