# 变更记录

## [0.3.3]

### 变更（Changed）

- 更名为 Cimod，首次开放源码，采用 GPL-3.0-only。Windows 启动入口为 `Cimod.py`，便携包使用 `Cimod.exe`。

### 修复（Fixed）

- 修复末段步行检查误删游戏原本可以完成的公交路径。
- 修复接驳准备排队或领取结果超时时，公交方案可能被清空的问题。
- 补救搜索达到上限时遗漏的可验证候选。搜索因预算不足未完成时，会单独报告。

[0.3.3]: https://github.com/JEREMETRO/Cimod/releases/tag/v0.3.3
