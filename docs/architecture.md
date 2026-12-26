# 架构

`Cimod.py` 经 `src/cim2_modifier.py` 启动 Qt 界面。原 Python 入口保留兼容。桌面页在编辑会话中保存草稿，由串行文件工作线程执行程序集检查、暂存改写、备份、复读和恢复。

| 模块 | 职责 |
| --- | --- |
| `src/model_settings.py`、`src/application/settings_schema.py` | 设置模型、输入验证与精确保存范围 |
| `src/application/editor_session.py`、`src/application/editor_service.py` | 草稿、目标身份校验、文件用例 |
| `src/assembly_editor.py`、`src/transit_install.py` | 托管程序集补丁安装、检查与升级 |
| `src/file_storage.py` | DLL 和设置的备份、提交及恢复 |
| `src/pov_component.py`、`src/pov_patch.py` | [第一人称视角](usage.md)的程序集检查、模板安装与移除 |
| `src/runtime/` | 游戏内托管运行时，包括公交搜索、首末步行和换乘计时 |
| `src/application/native_runtime.py`、`src/native/` | 本地原生运行时校验、切换及恢复 |

界面不直接改写 DLL。刷新与保存核对目标身份，保存时保留未知设置和未纳入当前范围的草稿。关闭日常活动编辑会保留已安装的日常活动设置。原生模式切换还要在同一文件事务内验证匹配的本地原生载荷。

## 公交算路

「算路算法优化」与「按运营时间选择公交」各自控制相应行为。距离选项关闭时由 `src/classic293` 提供直线距离算法。开启时，首末步行使用建筑门与站台的原生行人道路测距。Access V4 支持查询及保存路径评分，按事件区分真实道路步行和符合原生行为的末站完成。后者的计划时间不计道路移动耗时，亦不代表游戏动画或状态推进时间。起点无锚、道路搜索穷尽、请求失效、取消、超时和预算不足各按接口状态解释。旧接口保留其版本对应的语义。

阶段超时从实际开始处理就绪请求时计。候选仍为空且搜索队列存在活跃状态时，首个全局预算用尽可有限延续原搜索。具体兼容与验证边界见 [0.3.3 说明](releases/0.3.3-acceptance.md)。
