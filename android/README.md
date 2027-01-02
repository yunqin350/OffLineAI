# OffLineAI 手机版源码（v1.1.2 归档）

> **手机版暂不可用**：Android 版本目前在 ARM64 真机上加载本地模型失败的问题尚未解决，暂不提供手机版安装包。本目录仅归档历史工程源码，供后续修复参考，**不参与 v1.1.3 桌面版发布**。

## 目录结构

- `app/`：Android 工程源码与资源
  - `src/com/offlineai/mobile/`：`MainActivity.java`、`HubServer.java`、`Json.java`、`StartupBar.java`
  - `jni/arm64-v8a/`：预编译的 llama.cpp ARM64 运行库（未包含模型权重）
  - `assets/`：手机版前端与模型目录
  - `res/`：图标、启动图与主题资源
  - `AndroidManifest.xml`、`make_icons.py`、`patch_index_android.py`、`strip_method_params.py`
- `docs/使用说明-手机版.md`：历史版使用说明

## 构建说明

- 目标系统：Android 8.0+ ARM64；
- 工程没有附带 Gradle 工程文件，可按现有目录用 Android SDK 工具链自行组织构建；
- 仓库**不包含**任何 Android 发布签名密钥或证书，自行构建时请使用你自己的签名；
- `make_icons.py`、`patch_index_android.py` 等辅助脚本使用当前工作目录作为相对根目录，运行前请在对应目录执行。

## 已知问题

- ARM64 真机与模拟器加载本地模型失败，暂未修复；
- 后续修复后再恢复手机版安装包发布。
