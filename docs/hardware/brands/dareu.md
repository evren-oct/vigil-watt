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

## 被动读取配置应答

已由电量帧认领后，只读同会话中外部触发的 08 08 成功应答。含报告号共 17 字节，状态必须为零。地址 0000 长度 2 为回报率设置，地址 0002 长度 4 为档位总数与零基索引。各值和随后的校验字节相加，低八位必须等于 85。任一校验失败、档位超过五档或索引超界均丢弃。对外展示一基档位。回报率按直连型号过滤，1117 最高 1000 Hz，1196 最高 8000 Hz，不引用接收器速率。

不记录或拼接跨帧 DPI 表，缺少可靠的配置代次和分片归属。指针事件不能用于首次认领，也不更新电量时间。仅实现被动解码，不保证设备独立上报。电量应答同样排除非零状态。

[外部 Jm 测试](https://github.com/OpenMouse-Project/mouse-protocol/blob/a83006e23eaefc21c0abdbcbaaff031ecf49bd90/src/drivers/dareu/hid.test.ts) 仅提供合成参考，许可同上。两款直连机的接口、状态码和实际读数仍需复测。
