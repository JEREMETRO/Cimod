# Cimod 0.3.3

Cimod 首个开放源码版本，适用于 Windows 上的 Cities in Motion 2 v1.6.3。源码采用 GPL-3.0-only。

## 本次修复

- 修复末段步行检查误删游戏原本可以完成的公交路径。
- 修复接驳准备排队或领取结果超时时，公交方案可能被清空的问题。
- 补救搜索达到上限时遗漏的可验证候选。搜索因预算不足未完成时，会单独报告。

升级时，退出游戏，用新版重新读取目标 DLL，保存后再启动游戏。旧设置可继续读取。完整便携包保留全部原有组件，包括 17 个 64 位运行组件文件。

部分查询仍可能受搜索时限和预算限制，具体覆盖范围见 [0.3.3 验证说明](https://github.com/JEREMETRO/Cimod/blob/v0.3.3/docs/releases/0.3.3-acceptance.md)。

## Assets

| 文件 | 用途 |
| --- | --- |
| [Cimod-0.3.3-windows-x64.zip](https://github.com/JEREMETRO/Cimod/releases/download/v0.3.3/Cimod-0.3.3-windows-x64.zip) | 完整便携包。解压并运行 `Cimod.exe`。 |
| [Cimod-0.3.3-source.zip](https://github.com/JEREMETRO/Cimod/releases/download/v0.3.3/Cimod-0.3.3-source.zip) | Cimod 源代码，排除游戏文件、存档、备份及专有运行组件。 |
| [SHA256SUMS.txt](https://github.com/JEREMETRO/Cimod/releases/download/v0.3.3/SHA256SUMS.txt) | 校验下载。 |
