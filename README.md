# Cimod

### 修复

- 修复高速模拟下因公交算路反复重启、请求积压并超时，导致部分居民失去公交方案、公交分担率异常下降的问题。


### 构建

Windows x64 Python 3.12 安装 requirements-build.txt 中的依赖，准备 data/Mono.Cecil/lib/net40/Mono.Cecil.dll 和已验证的 data/runtime64，运行 ./build_portable.ps1 -BuildOnly。
