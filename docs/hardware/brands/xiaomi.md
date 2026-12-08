# 小米 Xiaomi（Redmi Buds 5 Pro — RFCOMM + SAFER+ 私有协议）

> 2026-12-08 起适配。**与迈从那类 2.4G HID 协议完全不是一条链路**：耳机走蓝牙经典 RFCOMM，
> 且认证前对一切请求静默——"连上了但没数据"就是这个原因。
>
> **证据来源**：帧格式、SAFER+ 算法与 TLV 布局来自第三方逆向项目
> [LeandroPG19/Buds](https://github.com/LeandroPG19/Buds)（与 Gadgetbridge 同源）；
> 本文所有结论都在本机 Redmi Buds 5 Pro 上复现过，真机日志见各节。
> 未经官方软件抓包，**写入类内容（§7 降噪）按 [safety.md](../safety.md) 视为待证**，
> 所以当前实现只提交只读部分。

## 1. 现状

| 部分 | 状态 |
|---|---|
| SAFER+ 算法 | ✅ 真机挑战/应答向量回归通过（`S1`）+ 真机实连一致 |
| 帧编解码 `FE DC BA … EF` | ✅ 单测（`F1`–`F3`） |
| TLV 电量解析 | ✅ 单测（`D1`–`D4`）+ 真机读到 80%/80% |
| 充电仓电量 | ✅ 真机读到 100%（耳机在仓时；取出后固定 FF，见 §6.1） |
| 充电标志 | ✅ 真机入仓翻转 0x50 → 0xD0（位 7） |
| RFCOMM 连接与认证状态机 | ✅ WinRT `RfcommDeviceService` 真机跑通完整八步握手 |
| 与 `BluetoothClassicWatcher` 的条目合并 | ✅ ID 对齐真机核对（都用 `btc:{AEP}`），Upsert 合并为一行；完整界面未实跑 |
| 降噪三档切换（关闭/降噪/通透） | ✅ 真机切通；生效有 1~3 秒延迟，见 §7.1 |

真机实测（2026-12-08，Redmi Buds 5 Pro / `48:73:CB:51:6E:4F`）：

```
服务名 xiaoai，通道 24（与 SDP 记录一致）
SAFER+ 预测/实机  F7FE2D0211BAB715EFE4C33AC740574D  ✅ 一致
认证              C0/51 payload 01 00              ✅ 通过
GET_DEVICE_INFO   电量 左80 右80 仓FF               ✅
```


> 为什么不能像迈从那样写成 `BatteryPluginBase` 子类：基类的入参是 `HidDeviceInfo`/`HidDeviceHandle`，
> 整个生命周期绑在 HID 接口上。耳机没有 HID 接口，只能像 `BluetoothClassicWatcher` 一样走独立数据源。

## 2. 传输

- 蓝牙**经典**（BR/EDR）上的 **RFCOMM**，不是 BLE。
- 控制服务 UUID：`0000fd2d-0000-1000-8000-00805f9b34fb`（5 Pro 上服务名 `xiaoai`）。
- **通道号按型号不同**（6 Play = 6，5 Pro = 24），**不要硬编码**，必须从 SDP 记录里读。
  Windows 上可免管理员读注册表：
  `HKLM\SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices\<地址>\CachedServices`，
  每个值是 SDP 记录，找含该 UUID（`1C` + 16 字节 UUID）的那条，通道号在协议描述符 `19 00 03 08 <ch>` 里。
- 用 WinRT `RfcommDeviceService` + `StreamSocket` 即可，不必自己 P/Invoke ws2_32 的 `AF_BTH`。

### 2.1 长连接的两个必踩陷阱

**① `LoadAsync` 不能"超时抛弃"。**

```csharp
// ❌ 会每 20 秒假死一次
var load = reader.LoadAsync(1024).AsTask(token);
if (await Task.WhenAny(load, Task.Delay(ms)) != load) break;   // load 成了孤儿任务
```

被丢下的 `LoadAsync` 仍在挂起，下一次调用它会抛
`COMException: 操作标识符不正确 (0x800710DD)`，整条会话作废。
实测表现：连接每 20 秒断一次、重连一次，读数只有重连那一刻是新的——
用户观感就是"大概一分钟才变一次"。

正确姿势：**主循环纯阻塞等推送，不设超时**；定时主动查询交给独立任务：

```csharp
var keepAlive = Task.Run(() => KeepAliveAsync(session, cts.Token));   // 每 5 秒发一次 GET_DEVICE_INFO
while (!cts.IsCancellationRequested)
{
    var frames = await session.ReadFramesAsync(cts.Token);  // 只等 LoadAsync，绝不抛弃
    ...
}
```

超时语义只在**认证阶段**用 `CancellationTokenSource.CancelAfter` 提供；
一旦超时就整个会话作废、换新 `DataReader`，这样不存在孤儿操作。

**② `DataWriter` 要加锁。**

主循环要应答 `REPORT_STATUS`，定时任务要发查询，两个线程写同一个 `DataWriter`。
不加锁会出现帧交错（字节级撕裂），耳机侧解析失败后直接沉默。

**③ 两只耳机电量经常不一样**（实测 80 / 90）。
整体值取较低那只，所以"显示值"和单只耳机的读数会对不上——这是设计如此，不是解析错。

## 3. 帧

```
FE DC BA | type | opcode | length(2, 大端) | [00] | seq | payload | EF
```

- `length` 数的是 **payload + seq**（请求），应答再加一个 `00` 填充字节。
- `00` 填充**只存在于应答**（type 不含 `0x40` 位）。
- 一次读取可能含多帧，按 `FE DC BA` 切开并校验长度与结尾 `EF`；不自洽就丢，不要猜。

| type | 含义 |
|---|---|
| `C4` | 主机发起的请求 |
| `04` | 应答 |
| `C0` | 耳机发起的请求 |
| `C7` | 耳机通知（**必须应答**） |

| opcode | 含义 |
|---|---|
| `02` | GET_DEVICE_INFO（电量在这里） |
| `08` | ANC |
| `09` | GET_DEVICE_RUN_INFO |
| `0E` | REPORT_STATUS（需应答） |
| `50` / `51` | AUTH_CHALLENGE / AUTH_CONFIRM |
| `F4` | NOTIFY_CONFIG（需应答） |

## 4. 认证（5 Pro 绕不过去）

耳机在认证完成前**不回任何请求、也不断开**——所以"通道通了但一直没数据"通常就是没认证，不是设备坏了。

| # | 方向 | 内容 |
|---|---|---|
| 1 | 主机 → 耳机 | `C4`/`50`，seq 0，payload `01` + 16 字节随机 |
| 2 | 耳机 → 主机 | `04`/`50`，`01` + 它对主机挑战的应答 |
| 3 | 主机 → 耳机 | `C4`/`51`，`01 00` |
| 4 | 耳机 → 主机 | `04`/`51`，`01` |
| 5 | 耳机 → 主机 | `C0`/`50`，`01` + **它自己的** 16 字节挑战 |
| 6 | 主机 → 耳机 | `04`/`50`（同 seq），`01` + `SAFER+(挑战)` |
| 7 | 耳机 → 主机 | `C0`/`51`，`01 00` = 通过，`01 01` = 拒绝 |
| 8 | 主机 → 耳机 | `04`/`51`（同 seq），`01`；随后发 GET_DEVICE_INFO / GET_DEVICE_RUN_INFO |

两个请求的 payload 都是 `ff ff ff ff`。

## 5. SAFER+ 的两个致命坑

`answer = SAFER+(1122333322111122333322111122333 3, key = challenge)`，128 位密钥、8 轮。

1. **密钥寄存器左旋必须是 3 位**，写成 5 位是公开实现里最常见的错误。
2. **`log(1)` 必须是 0**，写成 128 也是常见错误（`log(0)=128` 才是对的）。

两个错误都**不会报错**，只表现为第 6 步之后耳机彻底沉默。所以必须用真机向量回归：

```
challenge 9762e8a1836d32cc4b7b8605c553545f
answer    f7fe2d0211bab715efe4c33ac740574d
```

耳机会在**第 2 步**用它自己的挑战加密后回给你，所以它是免费测试预言机——能对上就说明实现正确。

## 6. 电量

认证后是 TLV 流：`[len][id][value…]`，`len` 含 id 与 value。

- **GET_DEVICE_INFO 的 id `07`** 是 `[左][右][仓]`，各一字节。
- **同一 id 在不同 opcode 下含义不同**：GET_DEVICE_INFO 的 id `00` 是**设备名字文本**，
  只有 REPORT_STATUS 的 id `00` 才是电量。混用会把 "Red…" 读成 82%/101%/100%。
  代码里用"长度必须是 3、每字节 ≤100 或 FF"这道校验挡住。
- 电量字节：**位 7 = 充电中**，低 7 位 = 百分比，`FF` = 未知（耳机从仓里取出时，仓固定报 FF）。

设备面只显示一个百分比（`DeviceStatus` 模型如此），取**两只耳机里较低的那只**；
两只都读不到时才退回充电仓的值。

### 6.1 仓电量的实测规律

同一台机器上连续观测（2026-12-08）：

| 场景 | 电量报文尾部 | 解出的值 |
|---|---|---|
| 耳机在耳朵上 | `04 07 50 50 FF` | 左 80% 右 80% **仓 FF** |
| 耳机刚入仓 | `04 07 D0 D0 64` | 左 80%**充电** 右 80%**充电** 仓 **100%** |

两条结论：

1. **仓电量只在耳机在仓时报**，取出来就是 `FF`。所以"读不到仓电量"通常不是协议问题，是物理状态。
2. **充电位随入仓翻转**：`0x50`（80%，放电）→ `0xD0`（位 7 置位，80% 充电中）。说明位 7 语义可靠，不需要额外校准。

⚠️ 仓内会周期性断连：同一次 84 秒观测里 RFCOMM 有 4 次连不上（耳机在仓里会挂起蓝牙）。
所以**不能因为单次读取失败就标离线**，`XiaomiBudsWatcher` 用连续 3 次失败才认定设备消失。

⚠️ 不要指望 BLE 广播：耳机在仓里也**没有**发出任何可解析的厂商广播（25 秒 + 84 秒两轮全程零命中）。
仓电量只能从 RFCOMM 的 `GET_DEVICE_INFO` 拿，没有旁路。

## 7. 降噪控制（唯一可写项，**当前实现未包含**）

> ⚠️ 本节只记录协议事实，**代码没有提交**：写操作需要官方抓包出处（[safety.md](../safety.md) §3），
> 现在的依据只是第三方逆向文档加本机试探。等拿到官方软件的抓包证据再启用。

这是整套协议里唯一值得写的操作，其余字段一律只读。

- 命令：`C4` / `08`，payload `02 04 <mode>`；耳机回一个空的 `04` / `08`。
- 模式值：`00` 关闭 / `01` 降噪 / `02` 通透。
- 当前模式：`GET_DEVICE_RUN_INFO`（`09`）应答的 TLV id `09`，一字节。
- 模式变化推送：`NOTIFY_CONFIG`（`F4`）里 `[04][00][0b][mode][strength]`。

### 7.1 实测：生效有延迟，且推送会积压

真机上连发三种模式，抓到的推送序列是 `1 → 2 → 1 → 1 → 1 → 2`，**不是按顺序一一对应**：

- 命令从发出到耳机真正切换有 **1~3 秒**延迟；
- 期间的 `REPORT_STATUS` / `NOTIFY_CONFIG` 会积压，读窗口短一点就只能看到上一档的值；
- 所以**不能拿"发完立刻读一次"下结论**，也不能只看推送。

写法上：发命令后等实际模式到位（轮询 `NoiseMode`，上限 6 秒）再给用户反馈，
否则界面显示"已切换"而耳朵里还是原样。`XiaomiBudsWatcher.SetNoiseModeAsync` 就是这么做的。

⚠️ `REPORT_STATUS`（`0E`）和 `NOTIFY_CONFIG`（`F4`）**必须应答**，不应答耳机后续命令会被静默丢弃。

## 8. 尚未实现

降噪**强度**（`NOTIFY_CONFIG` 里 strength 那个字节语义未验证）、自适应降噪、EQ、手势、佩戴检测、固件信息；5 Pro 的低延迟命令未知。
电量和降噪三档之外的字段，在不确认语义前不要动。

## 9. 来源

同协议的开源实现与本仓库的关系：

- [Gadgetbridge](https://codeberg.org/Freeyourgadget/Gadgetbridge)（AGPL-3.0）——帧格式、握手、SAFER+ 的参考来源。
- [Buds](https://github.com/LeandroPG19/Buds)（协议文档 + Python，含真机向量）。
- [MiBudsClient](https://github.com/CesurPolat/MiBudsClient)（GPL-3.0，Windows/Linux 客户端）。
- [XiaomayEarbudsWin](https://github.com/Apechi/XiaomayEarbudsWin)（MIT，同协议 Windows 实现）。

本仓库是**按协议重新实现**（`Plugins/Xiaomi/`），未复制上述代码，以保持 MIT 许可干净。
