# 安全政策

## 支持的版本

| 版本 | 是否支持安全更新 |
| --- | --- |
| v1.1.3 | :white_check_mark: |
| < v1.1.3 | :x: 建议更新到最新版本 |

## 报告漏洞

如果你发现安全问题，请通过 GitHub 仓库的 **Security → Advisories → Report a vulnerability** 私密报告，不要直接公开在 Issue 中。

报告时请尽量说明：

- 受影响的版本（电脑版 / U盘便携版）；
- 复现步骤与影响范围；
- 如有必要，附上脱敏后的日志片段。

请勿在 Issue、截图或日志中公开以下内容：

- `cloud.json` 中的在线模型 API Key；
- 个人目录路径、用户名、设备指纹或浏览器 Cookie；
- 本地模型对话内容与个人文件；
- Android 签名密钥（`.jks` / `.keystore`）或正式签名证书。

## 数据与隐私说明

- 离线模型推理完全在本机执行，不上传对话内容；
- 在线模型请求由本机 Hub 转发至你配置的 API 服务商，API Key 仅保存在本机 `cloud.json`，该文件已加入 `.gitignore`；
- 诊断信息、日志、缓存、用户插件与模型权重均属于本地运行数据，不进入版本库；
- 安装包不包含 `cloud.json`、`panel.json`、`logs/`、`cache/`、`webui/hub-config.js`、GGUF 模型权重或 Android 签名密钥。
