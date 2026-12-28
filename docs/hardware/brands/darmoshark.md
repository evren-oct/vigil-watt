# 达摩鲨 M3

> 仅离线回放。无运行插件或开关。下文描述参考协议，待取得真实配对及本体应答再评估接入。

[支持矩阵](../support-matrix.md) · [贡献者 #152](https://github.com/evren-oct/vigil-watt/issues/152) · [协议参考](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/c46ba83205b33097d26b7e22fb43f7fad679c5ec/src/drivers/darmoshark.cpp)

Darmoshark Mouse 1.6.5 的 config.xml 将 M3、N3、M3S 分别映射为 FF12、FF10、FF18，三者共享 FF30 和 FF31。只匹配实录 248A:FF30 MI_01、008C:0001、33/33/1001、输出 B2、Darmoshark RF Dongle。8 条输入报告不能代替 Feature 应答，不把 54 E2 当百分比。

查询使用 Feature 51，按报告长度补零。偏移含报告 ID。先 03，要求偏移 3 为 8A 24 12 FF 且偏移 7 非零。再 06，要求偏移 2 为 1、偏移 4 再次匹配同一身份、偏移 11 在 0–100。每步校验回显。54 E4 02 中止本轮。仅记录应答前缀，避开配对数据。协议有顺序依赖，使用离线回放验证，目录维护指纹及字段。

Windows 复测需保留脱敏的两步应答、两个不同电量点和官方同步显示，检查换绑 N3、休眠恢复及禁用开关。单测中的 Feature 帧均为构造。
