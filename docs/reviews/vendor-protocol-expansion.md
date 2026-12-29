# 现有厂商协议扩展

基线 dev 54aed683dfeb69872a78fd143e78c8557f2a16a5 含 #176（b9052ed）。分支 feat/vendor-protocol-expansion。只读静态研究及离线验证，未连接硬件。开发环境使用既有 #176 源码快照，按远端核对修改文件，.NET 8 Roslyn 单独编译 Core 和测试程序集并用 VSTest 执行，未执行 Windows 解决方案构建。

## 第一阶段

- 游狼 6 款 11 身份沿用两族，新增 USB 录制条件核对。拒绝 3817、错误集合、长度或报告号。参考 [Battery Hub](https://github.com/battery-hub/battery-hub/blob/b4062f7d57128b92d819fd7f989e29a7dbc31002/src/main/hid/drivers/table.js)，上游通用接收器标签不能证明配对型号。
- 达摩鲨按[公开实现](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/darmoshark.cpp)扩展 M3S 与 Nordic 回放。FF31 严格核对 FF18，FF30 仍只认 FF12。N3 缺少协议验证。1915 的 0723 区分 8C/8E，0725、0734 限 8C，拒绝 072D 有线和不同校验布局。共享通道缺少本轮应答归属及驱动共存验证。两品牌无运行授权，无新增 Supported，新增 4 款离线产品、4 个接收器路由，未把有线计作新产品。
- 公共层已有显式 Feature 长度、逐次 CanStart 与 PendingWrites。同步原生调用仍可能阻塞，未增加查询或重试。
- 基线 2569 通过，第一阶段 2581 通过。两次同为 2 失败（hid.dll 的 QueryRunner_WriteFailureReturnsNull、EnginePoll_InvalidPercent_ReturnsAnsweredWithNullPercent）及 1 跳过（Darkrim CRC）。新增均为构造测试。

## 第二阶段

第一阶段提交 a6ec438。因科特改为按型号代码维护能力和许可，已确认 G23 才允许第二步，换型重探。机械师显式验证 21 字节传输并删除完整报文日志。新增 Super Nova 接收器 3537:103E 只读离线匹配，未启用新操作。第二阶段 2582 通过，失败与跳过同基线。下一步核查共享键盘归属。

## 第三阶段

第二阶段提交 903e3c4。收窄共享接收器和报文授权。X87 只保留 MI_03、33/33、ID 0、X87 或历史产品串 2.4G Dongle；通用串仍不能唯一识别本体。S9 限 0/0/64。GANSS 按名单匹配。凌豹禁止跨键鼠复用，狼途同一设置键保留两个执行器，飞智不改变两代档位。2592 通过，失败与跳过同基线。下一步核对大目录及操作级校验。

## 第四阶段

第三阶段提交 886bef6。VGN 验证实际路径全部标记和被动回退规则。ATK 控制路径核对 ID 与长度。狼蛛 HERO 68 Air 逐片和 ACK 沿用本轮操作类型，等待结束复查时限与授权。公共 IsOutput 同时检查 ID、声明长度及实际字节，GetFeature 拒绝额外载荷。两次 2593、2594 通过，失败及跳过同基线。下一步为候选证据、回放与独立复查。

## 第五阶段与跨阶段补证

第四阶段提交 e43cfd5。复查外部实录后新增 GS3075T 运行路由和 23 款游狼 Feature 录制目录。新增独立的 21 字节 Telink 与共享 3854 回放。见[高斯](../hardware/brands/ganss.md)、[游狼](../hardware/brands/gwolves.md)、[达摩鲨](../hardware/brands/darmoshark.md)。候选工具与生产目录隔离。最终 2609 通过、2 失败、1 跳过。待补汇总及验收说明。
