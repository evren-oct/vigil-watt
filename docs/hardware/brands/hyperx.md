# 极度未知 HyperX · Pulsefire Haste 2 S

[03F0:0BB8 的验证状态](../support-matrix.md)。本页仅记录 haste-universal，不向同品牌其他设备继承。

接口 FF90/FF00，Windows 输入长度 64 字节（含报告号）。只接收 51 02，随后为百分比及充电码（0 放电、1 充电、2 满电）。拒绝 ACK 和 51 01 配置帧。0AB8 及另一代 Haste 2 不继承。保留 [CF2](hyperx-cf2.md) 的独立耳机解析。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。解析前和向基类返回前检查句柄、会话和撤销状态。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [src/hyperx/universal.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/hyperx/universal.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

[NGENUITY](https://row.hyperx.com/pages/ngenuity/h) 仅作驱动入口。0BB8 是接收器，显示接收器名，不据此推断已配对鼠标的型号或能力。CF2 仍按 180 秒心跳判定，鼠标无心跳依据，因此基类按接口选择静默阈值。

## 当前配置录制回放

仅供离线分析同一 0BB8 会话中已经确认对应的请求和应答。必须由采集方保证无交错，解码器不能从字节判断会话归属。请求为 64 字节，含报告号，以 32 02 00 开始，余下全零。槽位 0 指向当前表，槽位 1 指向板载表。33 02 应答本身无法区分两者，不接入被动状态发布。

目录 liveTableRecording 保存长度、字段位置、步长和本型号回报率码表。按启用掩码验证物理槽号，返回从 1 开始的已启用档位序号及总数。禁用槽、保留位、超出 26000 的 DPI、未知回报率或错误帧头均拒绝。Hz 是设置值。测试为合成配对数据，无真机验收。

参考 [当前槽读取](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/hyperx/universal-hid.ts) 和 [表格样例](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/hyperx/universal-hid.test.ts)，许可同上。
