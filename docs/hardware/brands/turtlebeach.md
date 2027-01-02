# 乌龟海岸 Stealth 600X Gen 3（Stealth 600 MAX）2.4G 电量

> 接收器 `VID_10F5&PID_2275`（自报 **Stealth 600X Gen 3**，厂商 **Turtle Beach Corp**，固件 6.163.1646.0）。
> 2026-10-25 本机实测：接口指纹与产品串用只读探针、协议用 SGSI 问答 + Swarm II 对话采样（全程见 §6 复现手法）。
> 帧布局与键位语义交叉验证自开源项目 [Neap](https://github.com/lykosapps/Neap)（Stealth Pro II / Atlas Air 实测整理，MIT 协议）。
> 索引与其它设备见 [protocols.md](../protocols.md)。

## 1. 实测身份与认领判据

| 判据 | 取值 | 说明 |
|---|---|---|
| VID / PID | `0x10F5` / `0x2275` | 乌龟海岸自有 VID（非借用号段），PID 是本型号接收器专有 |
| usage page / usage | `0xFF13` / `0x0001` | RACE 厂商集合（mi_03 的第 2 个 collection） |
| 输入 / 输出报告长度 | 62 / 62 | |
| 输出 report ID | `0x06`（输入为 `0x07`） | 从 value caps 实测读出 |

同设备 mi_03&col01（消费者键 0x000C，2B）不碰。连接方式按结构推断为 2.4G、来源记 `Inferred`：认领的是随机附带的 USB 2.4G 接收器厂商集合，有线连接走另一 PID（Neap 目录，本机未验证）；接收器没有命名体系，不显示体系标签。**本协议是全仓库第一个"无中断交互"设备**：
接收器控制接口上应答**不经过中断管道**（Swarm II 全程对话期间 ReadFile 零帧），读必须走 `HidDeviceHandle.GetInputReport`
（`HidD_GetInputReport`，GET_REPORT）；写入先走 `WriteOutput`（WriteFile，12-30 真机验证可得到应答），只有提交前失败才回退
`SendOutputReport`（`HidD_SetOutputReport`，SET_REPORT）——控制传输一旦超时会把句柄会话标为未知并隔离，所以不把它放在第一位。
另注意 GET_REPORT 无新数据时**回显上一份报告**，调用方按"与上一份相同即跳过"去重。

## 2. RACE-over-HID 协议（Neap 命名）

Swarm II / Neap 在 62 字节报告上承载 Airoha RACE 协议，上层是 ASCII JSON（`{"OR":"GSI","KVP":{…}}`）。

**SGSI 查询帧**（读 general state 0x2xx，含电量）：

```
06 18 00 05 5A 14 00 02 99 48 01 FB c1 c2 00×7 61 00 "SGSI" …补零到 62
```

- `06` 输出 report ID；`18 00` 总长 LE；`05` RACE start；`5A` 命令（应答为 `5B`）；`14 00` inner 长 LE
- `02 99` RACE 命令号 0x9902；`48` 常量；`01` 无参数动词；`FB c1 c2` **消息计数器（大端）**
- **计数器 0 会被设备静默丢弃**（真机实测：`FB 00 00` 无应答、`FB 00 01` 立即应答）；从 1 起每帧递增、0xFFFF 回绕
- `61 00` 读 tag；动词 ASCII `SGSI`

**应答**：多份 62 字节 input 报告（ID 07）续传：`07 <本报告有效字节数 LE16> <载荷>`，
有效字节数为 0 表示整段有效（完整帧报告）或未标注（截到 61 字节用）；长 JSON 任意位置拆分、
`}}` 结尾。窗口内还混有设备自发通知（蓝牙信号 `{"UP":"BT","KVP":{"310":"-34"}}` 约每 10 秒一条）与
开机通知爆发（Airoha 层 `05 5c/05 5d` 帧，含固件版本 key 0x1c07）——解析靠找键，不需要剥离它们。

**电量键**（与 Neap 在 Pro II 实测一致，本机亦验证）：

| GSI 键 | 含义 | 实测值 |
|---|---|---|
| `240` | **电量百分比**（十进制字符串） | `"240":"92"` |
| `250` | **充电标志**：`1`=充电中，`0`=未充/已满 | `"250":"0"` |
| `220` | 设备名 | `"My Headset"` |
| `310`/`320` | 蓝牙/2.4G 信号 dBm | `"-33"` |

解析在字节流里锚定 `"240":"`（前导引号防 `"1240"` 误配），多次出现取最后一次；电量 0 视为休眠占位不采信。

## 3. 问答时序（真机实测 + Neap 同款）

- 写后等 **100ms**，再紧循环 GET_REPORT 收碎片；单次读约 100ms，窗口 1.2 秒足够。
- 设备**丢弃背靠背请求**——一次只发一帧，别在窗口内重发。
- 回显去重必须做：无新数据时连续 GET_REPORT 返回同一份上一报告。
- 本机实测：与 Swarm II **同时运行也能得到应答**（两次探针 + 应用内认领均在 Swarm II 运行时完成）；
  Neap 的忠告是"信道同时只该有一个程序用"，若遇到持续无应答优先怀疑 Swarm II 占道。

## 4. 安全边界

- **会写帧**（SGSI 查询，语义为"读设置"），`PluginEnabled["TurtleBeach"]` 默认 **false**；开插件即授权。
- 进 15 秒发现节拍（`SupportsDiscoveryProbe`，`ProbeCooldown` 10s）：耳机关机后再开最多 15 秒进列表；耳机关着时最坏 1 帧/15 秒，认领后 `Attach` 零写入。熔断期按 `BreakerProbeInterval` 30s 半开探活（失败不记账）。
- **授权走基类正规入口**：主机主动操作一律经 `AuthorizeHandle` 安装的策略放行，默认全部拒绝（`AllowsActiveOperation => false`）。本插件覆写 `AllowsActiveOperation`（仅 BatteryRead / DiscoveryProbe 且接口判据成立）与 `AllowsRequest`：出——只认 `TurtleBeachCodec.IsSgsiQuery` 的 62 字节帧（中断 OUT，或其提交前失败后的 SET_REPORT 回退）；入——仅 7 号输入报告、整报长度的 GET_REPORT（基类默认拒绝 GetInput，这里显式放行）。
  2026/12/30 之前只在 `ProbeAsync` 里临时 `Authorize` 一次，认领后策略即被基类换回默认：60 秒轮询每轮都没发帧却记成失败，熔断百余次、电量只在认领那一刻读过。
- 写点纵深防御：`QueryAsync` 发帧前再校验开关 + 完整接口判据（GANSS 同款）。
- 熔断/退避沿用基类 + 插件自报失败（`ReportPollFailure`）：连续 3 次无应答 → 停写退避（不标离线，保留最后一次读数）；许可被拒 / 写入超时隔离的那一轮不计失败。
- 累积缓冲上限 8192 字节，防异常态无界增长。

## 5. 未验证项

- **充电语义只有 Neap 的 Pro II 结论**（250=1 充电中、插线满电=0）：本机未采样充电态。插线后看日志
  `乌龟海岸 SGSI 电量: … 充电标志=` 回填即可。
- **耳机被关闭/超出范围**：接收器还在时 SGSI 的行为未采样（推测无 GSI 应答 → 3 轮失败停写退避，半开探活 30 秒一次等它回来）。
- **其它 Stealth Gen 3 型号**（700 Gen 3 等，PID 不同）：判据锁死 `2275`，未验证不放宽。
- **电量 0 一律丢弃**：无样本区分"真没电"与"休眠占位"，与 GANSS 同策略。
- 有线连接（耳机插线）走 `10F5:22xx` 另一 PID（Neap 目录里 Pro II 是 229E），未验证。

## 6. 复现与验证手法

```powershell
# 接口指纹与产品名（只读）
python scripts/probe-hid-caps.py "VID_10F5&PID_2275"
# 被动嗅探中断管道（预期零帧——证明应答只在控制传输上）
python scripts/sniff-hid-passive.py "VID_10F5&PID_2275" 60
# 发一帧 SGSI 并收应答（会写帧；确保理解 §2/§3 后再用）
python scripts/probe-tb-sgsi.py
# 采样"最新 input 报文"回显，旁观 Swarm II 与设备的对话（只读）
python scripts/sample-tb-lastreport.py 45
```
