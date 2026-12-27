# 五厂商只读遥测进度

2026-12-28，基线 dev 和 feat/vendor-b2-b3 均为 072b081。接续本分支 25 个修改文件及新增 GameSir 目录文件，未触碰硬件。提交以远程分支历史为准。

## 证据与适用范围

| 品牌 | 本轮处理 | 待验或不适用 |
| --- | --- | --- |
| [VGN](../hardware/brands/vgn.md) | #172 的 F506 有线、F505 接收器按产品串、集合和报告约束读取电量与充电，保留受限监听 | 需 Windows 插拔和休眠回归。F505 不推断配对本体。蜻蜓 3 Ultra、Pro Max 不按名称扩展。北通不在范围内 |
| [ATK/VXE](../hardware/brands/atk.md) | 隔离 11D9 接收器命名，收紧查询授权 | A9 Ultimate 的 11B6 需同次描述符及应答，FF04 配置口不适用 |
| [狼蛛](../hardware/brands/aula.md) | F99 MAX 两页之间重复首页即丢弃。#115 SC580 仅有 D1 通知。#134 SC360 由既有 M3602 处理 | 需 SC580 查询应答和共享集合重连回归，保留仅监听路径 |
| [飞智](../hardware/brands/flydigi.md) | 区分 APEX5/6 型号、报告长度和超时。#135 仅含雷柏 24AE:14A5 | APEX4 需飞智接口下分模式采集充电、休眠和恢复，未启用 |
| [盖世小鸡](../hardware/brands/gamesir.md) | #131 仅为需求清单。依据开源实现单列 3537:1098 MI_02 FF7A 电量查询，日志排除地址 | 启明星 2 待真机对照两个电量点和断连重连。游戏输入集合不适用，有线、其他模式和充电未知 |

未新增 DPI、档位、回报率声明。目录未映射身份 VGN 157 → 155，ATK/VXE 272，狼蛛键盘 49。身份数不等于设备数。各型号的原始来源和接口约束见上表链接及[矩阵](../hardware/support-matrix.md)。

## 离线验收

Linux .NET 8 x64 基线通过 2528，失败 2，跳过 1。两项失败为 ProtocolSchemaTests.QueryRunner_WriteFailureReturnsNull 和 ReadingStateTests.EnginePoll_InvalidPercent_ReturnsAnsweredWithNullPercent。五品牌修改后通过 2534，失败项和跳过数不变，前次专项 445 通过。补充脱敏日志后重建零警告、零错误，五品牌及 Pulsar 筛选复测 340 通过。两项基线失败均因 Linux 缺少 hid.dll。

Windows 全解决方案和硬件未验证。按[构建说明](../dev/build.md)在 Windows 执行以下命令，再按各品牌文档核对样本、撤权和重连。

```powershell
dotnet build VigilWatt.sln -p:Platform=x64
dotnet test src/tests/VigilWatt.Core.Tests/VigilWatt.Core.Tests.csproj -c Debug -p:Platform=x64 --no-build
```
