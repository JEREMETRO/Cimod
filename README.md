<p align="center">
  <img src="docs/assets/logo.png" alt="Cimod 标志" width="96">
</p>

# Cimod

Cimod 是 Cities in Motion 2 的游戏修改器，围绕游戏机制、玩法、程序运行和画面显示进行全面优化，让居民出行与城市生活更贴近现实，让游戏运行更流畅。你可以调整不同群体的出行偏好、公交算路和日常活动，也可以按需启用性能优化与游戏修复。

[![版本 0.3.3](https://img.shields.io/badge/版本-0.3.3-blue)](https://github.com/JEREMETRO/Cimod/releases/tag/v0.3.3)
[![平台 Windows](https://img.shields.io/badge/平台-Windows-0078D4)](#快速上手)
[![许可证 GPL-3.0-only](https://img.shields.io/badge/许可证-GPL--3.0--only-green)](LICENSE)

## 主要功能

### 出行偏好

你可以分别调整蓝领、白领、学生、商务人士、退休人员和游客的出行偏好，决定他们在选择交通方式时，有多重视时间、费用和服务质量，以及有多倾向于开车。这些设置会影响居民如何比较步行、公交与私家车，也让同一套交通网络能够呈现不同群体的出行差异。

### 公交出行

公交出行页用于调整乘客如何寻找、比较和乘坐公交。算路算法优化改进了直达与换乘方案的搜索，并将首末步行和候车纳入行程估计。当不同线路能够完成相同行程时，共线选乘机制允许乘客搭乘符合条件的其他线路。

你可以启用运营时段判断，让乘客结合首末班和停运间隔考虑线路是否可用，并设置首班等待上限。换乘代价、最多乘坐线路数和搜索强度也可以调整；随机候选范围则决定哪些时间相近的方案能够参与选择，使乘客的选择保留一定差异。

### 日常活动

日常活动页用于调整居民一天中的活动与出行安排。你可以设置上班、上学、下班和休闲活动的时间，并调整出行时间的分散程度，从而改变城市高峰出现的时段及其集中程度。

除了调整时间，你还可以选择活动生成方式，按不同日型和居民群体配置活动组合及比例。这些设置共同决定居民何时出门、进行哪些活动，让工作日与休息日、不同群体之间的生活节奏有所区别。

### 游戏修复

游戏修复页集中提供程序运行、画面显示和游戏功能方面的修复。模拟进程优化用于改善运行效率，完整包还提供切换至 64 位运行所需的组件。高分屏适配改善高分辨率下的界面与文字显示，并优化绘制开销；对象显示修复通过分批绘制线路、车辆和站点标记，处理大量对象同时显示时的缺失问题。

创意工坊地图载入修复会缓存地图，并在载入前检查文件。多人线路同步修复用于同步线路和车站操作，在检测到失步时暂停游戏并留下诊断记录。此外，你可以启用定时快速存档与每日存档，设置保存间隔、城市名称和存档位置。

![Cimod 出行偏好页，包含居民组与交通方式偏好设置](docs/assets/screenshots/preferences.png)

## 快速上手

适用于 Windows 上的 Cities in Motion 2 v1.6.3。

1. [下载完整便携包](https://github.com/JEREMETRO/Cimod/releases/tag/v0.3.3)，解压并运行 `Cimod.exe`。
2. 退出游戏，选择游戏目录中的 `CIM2_Data/Managed/Assembly-CSharp.dll`。
3. 调整设置，选择“保存全部更改”，确认文件和备份位置。
4. 保存成功后启动游戏。保留自动备份及 DLL 旁的 `.cim2mod.json`。

升级时，用新版重新读取目标 DLL 并保存。

## 文档

[文档索引](docs/README.md) · [使用指南](docs/usage.md) · [常见问题](docs/troubleshooting.md) · [变更记录](CHANGELOG.md) · [开发说明](docs/DEVELOPMENT.md)

[参与开发和报告问题](CONTRIBUTING.md) · [报告安全问题](SECURITY.md) · [GPL-3.0-only](LICENSE) · [第三方许可](THIRD_PARTY_NOTICES.md)

Cimod 是 [JEREMETRO](https://github.com/JEREMETRO) 开发的非官方项目。同一作者还维护统计与规划工具 [CimStats](https://github.com/JEREMETRO/CimStats)。
