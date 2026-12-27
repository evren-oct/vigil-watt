# 渴创 Keychron · M6

[3434:D060 的验证状态](../support-matrix.md)。本页仅记录 launcher-m6，不向同品牌其他设备继承。

接口 FFC1/0001，Windows 输入长度 64 字节（含报告号）。仅通过直连 M6 的 B4 06 有效电量帧认领。Launcher 模块 20706 的外部分析表明正文偏移 19 为低七位百分比和高位充电。档位和回报率依赖独立的工作模式与档位表，不能仅凭状态帧选择。Link-KM D029 需要配对身份，Z6 Ultra 8K D028 与 VIA 接口均排除。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [src/keychron/index.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/keychron/index.ts)
- [src/drivers/keychron/mouse-8k-hid.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/keychron/mouse-8k-hid.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

## Launcher 会话内的指针解析

工作模式来自 B6 02，不能从 USB 枚举路径或接收器 PID 推断。仅在同一打开句柄中使用自报 VID、PID 一致且模式为 USB 的版本报告。接受含报告号 21 字节及 Windows 补齐到 64 字节的形态。匹配窗口暂定 2 秒，按单调时钟计时，属于软件限制。下一条 B4 06 会消费该上下文，即使帧损坏也不复用。句柄重建后重新取证，自报身份冲突时丢弃旧会话并请求重探。无主动查询、无配置写入。

支持协议 5 和 6 的基本表。协议 5 从状态报告读取功能标志，协议 6 从版本报告读取。若声明独立 XY 表或独立回报率表，分别跳过对应字段。USB 档位从零基转一基，只在有效档数内读取小端 DPI。回报率需先验证档位再按表查设置值，仅接受此型号范围内的 125、500、1000 Hz。不得按默认值补零、越界或未知编码。无配对证据的完整电量帧仍可更新电量，不能刷新指针观测时间。

[Launcher 官方说明](https://www.keychron.com/blogs/news/how-to-set-pointer-and-report-rate-on-launcher) 用于核对功能。字段依据为 [公共解析说明](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/keychron/launcher-mouse.ts) 和 [M6 测试样例](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/keychron/mouse-8k-hid.test.ts)，许可同上。仍需验证窗口、补齐长度及版本报告中的身份字段。没有套用 [Issue 77](https://github.com/evren-oct/vigil-watt/issues/77) 中 Z6 接收器的结论。
