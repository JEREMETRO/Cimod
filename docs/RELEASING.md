# 构建与发布

在 Windows x64 Python 3.12 环境中，按[开发说明](DEVELOPMENT.md)安装依赖。应用版本见 `VERSION`，DLL 与设置的兼容结构独立演进。

## 本地构建

运行 `./build_portable.ps1 -PythonExe <解释器路径> -BuildOnly`，得到 `build/local/v<版本>/package/Cimod.exe`。公开源码 ZIP 解压并备齐本地构建输入后可使用该入口。构建需 Mono.Cecil 0.11.5 和与清单匹配的 `data/runtime64`。完整便携包继续内嵌该 64 位组件。此入口跳过完整候选验证。

## 完整候选

运行 `./build_portable.ps1 -PythonExe <解释器路径>`，在 `build/staging/v<版本>` 生成候选。使用同一个解释器核查完整测试结果、实际冻结 EXE、该 EXE 生成的 DLL 及其隔离游戏证据。验证用的游戏程序集和存档必须来自合法本地安装，并为每份证据记录匹配的产物哈希。离线 OD、Qt 预览、原生实机和历史结果分别记录。发布命令及其当版要求见脚本和 `src/release_checks.py`。

## 公开源代码

使用 `python tools/export_public_source.py <输出ZIP路径> --revision <已提交版本>` 从明确的提交生成白名单源码 ZIP。正式公开分发前逐项核对 ZIP 清单、许可和可构建性，再以获准的公开仓库发布。历史研究资料、游戏文件、存档和备份留在本地。准备候选或源码 ZIP 无需推送远程。
