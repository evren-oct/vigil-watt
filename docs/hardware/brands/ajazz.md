# 黑爵 Ajazz · NJ07 MC

[A8A4:2167 的验证状态](../support-matrix.md)。本页仅记录 nj07-v1，不向同品牌其他设备继承。

接口 FF01/0010，Windows 输入长度 64 字节（含报告号）。仅直连身份。外部资料给出面板 nacodex.yjx2012.com 的 V1 命令 30，正文偏移 7、8 为电量及充电。输入报告号 F0 仅有外部测试支持，待复测。接收器 A8A5 和共享 3151:402D 不纳入。与 [AK870](../devices/ak870-ml903.md) 分流，鼠标禁止走键盘 Feature 查询，键盘无应答只退避。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [src/ajazz/index.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/ajazz/index.ts)
- [src/drivers/ajazz/hid.test.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/ajazz/hid.test.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

[NACODEX 面板](https://nacodex.yjx2012.com/) 为外部资料列出的入口，未取得可核验版本。仅映射充电码 0 和 1，其他值保留未知。

## 被动配置应答

只在 NJ07 MC 已由电量帧认领后解析 64 字节 F0 0E。以含报告号的帧计，偏移 10 为回报率设置码，11 为档位总数，12 为一基档位，13 起按小端 u16 排列 DPI。只显示单个 DPI 值，不补造另一轴。设定值不代表实测吞吐率。码 2 映射为 250 Hz 来自协议解码表，面板是否提供该选项另计。

档位超过总数、未知回报率、偏移 14 至 16 全零或全 FF、选中 DPI 越界或不符合步长时丢弃整次指针更新。不把厂商默认值当作设备上报。指针帧不认领、不刷新电量，先于电量到达的报告不缓存。AK870 查询路径不处理这类帧。

字段语义另见 [OpenMouse NJ07 读取流程](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/ajazz/hid.ts)，许可同上。外部资料引用固件 2.0.1，仍需 Windows 真机复核报告号和各档位。

## AK870 查询隔离

保留旧键盘 F7 电量查询，要求 USB HID 路径与枚举 VID、PID 一致。仅允许键盘状态集合的 BatteryRead。发起前、等待后及消费应答时复检原句柄会话和即时授权，原生调用仍通过统一闸门。撤权或换句柄时丢弃旧结果。有效应答先清零退避，只有协议明确报告休眠才请求离线。鼠标无主动操作许可。
