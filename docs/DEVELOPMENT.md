# 开发说明

Windows 桌面程序从 `Cimod.py` 启动，`CIM2_Modifier.py` 保留旧调用兼容。构建环境与依赖如下，打包流程见[发布说明](RELEASING.md)。

| 路径 | 用途 |
| --- | --- |
| `src/ui/`、`src/application/` | Qt 界面、编辑会话、文件操作与诊断 |
| `src/runtime/` | 注入游戏托管程序集的运行时代码 |
| `src/native/` | 原生互操作源码及第三方许可 |
| `tools/` | 模板生成、验证及公开源码导出 |
| `data/`、`jobs/`、`exports/` | 本地依赖和夹具、实验结果、归档 |

普通源码构建需 Windows x64 Python 3.12、`requirements-build.txt` 和 Mono.Cecil 0.11.5 的 `data/Mono.Cecil/lib/net40/Mono.Cecil.dll`。公开源码不附原版程序集、存档、专有原生载荷或历史验证夹具。完整便携包构建还需准备与 `src/runtime64_contract.py` 清单哈希匹配的 `data/runtime64`，打包器会校验并内嵌该组件。

首班等待上限的代码初始化值为 60 分钟，恢复预设为 30 分钟。0.3.3 的一次专项验证使用了 45 分钟。

src/validation_manifest.py 是本地测试清单。`python tools/run_validation.py` 执行整组验证，`--only` 可选定专项。部分测试需自备合法安装、原版 DLL、旧版夹具及运行环境。运行时有改动时，按相应的 `tools/build_*.py` 入口重建模板。仓库基础 CI 仅检查 Python 语法，实际游戏行为、冻结包和产品发布另按[发布规范](RELEASING.md)验证。

需要原生 Unity 托管代码的专项可通过 `CIM2_MANAGED_ROOT` 指向本地游戏的 `CIM2_Data/Managed` 目录，不依赖维护者机器上的绝对路径。

## 本地启动与构建

准备 Python 3.12 x64 和上述本地依赖后，在仓库根目录执行：

```powershell
python -m pip install -r requirements-build.txt
python Cimod.py
./build_portable.ps1 -PythonExe <Python解释器路径> -BuildOnly
```
