# Cimod

Cimod 是 Cities in Motion 2 v1.6.3 的 Windows 修改器。它可编辑居民出行偏好、公交寻路和运营时段、日常活动及游戏修复。0.3.4 增加可自定义间隔和上下行时刻表。在「公交出行」中，相关开关位于公交算路补丁之后。详见[变更记录](CHANGELOG.md)与[验证范围](docs/releases/0.3.4-acceptance.md)。

## 使用

1. 退出游戏。运行便携包中的 `Cimod.exe`，选择游戏目录 `CIM2_Data/Managed/Assembly-CSharp.dll`。
2. 在“出行偏好”“公交出行”“日常活动”“游戏修复”中修改设置，选择“保存全部更改”，核对目标和备份路径。
3. 保存成功后重启游戏。保留 DLL 旁的 `.cim2mod.json` 及备份。升级 Cimod 后，重新读取目标 DLL 并保存以升级补丁。

如果已有 DLL 无法识别，可以在提示框中选择「尝试修复」。程序会用原版 DLL 备份和上次保存的配置重建，经验证后替换。旧版保存的文件会尝试从现有 DLL 和随附配置中恢复设置。修复前的文件保存在备份目录的 `before-repair` 文件夹。

“恢复备份…”恢复所选 DLL 和对应设置。多人联机请确保各方使用相同 DLL 及兼容设置。公开源码归档不含游戏程序集、存档或专有 64 位运行文件。完整便携产品仍按原构建方式内嵌匹配的 64 位运行组件。

## 从源码运行或构建

准备 Windows 上的 64 位 Python 3.12。新建虚拟环境，安装锁定依赖。检查或修改游戏 DLL 以及构建便携包时，需要自备 Mono.Cecil 0.11.5，将 `net40` 版本的 `Mono.Cecil.dll` 放在 `data/Mono.Cecil/lib/net40/`。

```powershell
py -3.12 -m venv .venv
$python = (Resolve-Path .\.venv\Scripts\python.exe).Path
& $python -m pip install -r requirements-build.txt
& $python .\Cimod.py
.\build_portable.ps1 -PythonExe $python -BuildOnly
```

完整便携包还要求在构建前备齐与清单匹配的本地 `data/runtime64`。本地构建输出位于 `build/local/v0.3.4/package/Cimod.exe`。完整候选验证另外要求本机游戏与验证夹具。见[开发说明](docs/DEVELOPMENT.md)与[构建和发布说明](docs/RELEASING.md)。

Cimod 源码采用 [GPL-3.0-only](LICENSE)。随附第三方文件适用其各自[许可](THIRD_PARTY_NOTICES.md)。Cities in Motion 2 及游戏文件归各自权利人所有。
