# 达尔优 Dareu · A950 PRO Mg / Wing

[260D:1117/1196 的验证状态](../support-matrix.md)。本页仅记录 jm，不向同品牌其他设备继承。

接口 FF02/0002，Windows 输入长度 17 字节（含报告号）。仅登记两个直连身份，还需同序列号的 FF05/0000 服务集合。Jm 面板 jmdevice.v_1.3.24.js 的外部分析指向 08 04 回应，正文第 5 字节（从零计）为电量，下一字节 1、2 表示充电，其他留空。共享接收器 1114、1154 需要配对身份，暂不认领。

## 接入边界

仅监听符合接口条件的输入报告。需要设备自行上报或其他程序触发应答，独立运行可能始终没有读数。只有完整匹配且百分比有效才认领。静默不判离线，连接方式保持未知。
新条目的电量、充电、DPI、档位、回报率均为 Unverified。无主动操作许可。合成测试只验证字段约束。复测时请提供 Windows HID 接口描述、带报告号的完整报文、同时刻官方读数及拔插前后对照。

## 证据

- [src/dareu/index.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/dareu/index.ts)
- [src/drivers/dareu/hid.ts](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/dareu/hid.ts)

OpenMouse mouse-protocol（AGPL-3.0）仅用于核对协议事实，未移植源码或打包第三方资源。未独立核验厂商线上脚本。

[A950 Wing 产品页](https://dareu.com/products/dareu-a950-air-35g-8k-ultralight-weight-wireless-gaming-mouse/) 仅作型号核对。两款共用 jm 解析。服务集合来自接收器描述，直连端是否同时存在该集合和可靠序列号待验证，缺失时跳过。
