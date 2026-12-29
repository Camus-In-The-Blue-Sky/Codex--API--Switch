# Codex Switch

Windows 上的中文 Codex CLI 配置管理器。用独立的 `CODEX_HOME` 在 ChatGPT 官方账号、OpenAI API 和多个第三方中转站之间切换，也可以同时开几个终端，分别使用不同的模型和历史记录。

**[下载 Windows x64 便携版](https://github.com/Camus-In-The-Blue-Sky/Codex--API--Switch/raw/refs/heads/main/dist/CodexSwitch.exe)** · [SHA-256](dist/SHA256SUMS) · [使用与恢复指南](docs/GUIDE.md) · [测试记录](docs/TESTING.md)

> **v1.0.1-preview.1** · 预览版，程序尚未签名。已在 Windows 上通过 51 项本地检查。尚未完成真实账号授权和付费 API 请求测试。独立社区项目，与 OpenAI 无隶属关系。

![浅色模式下的第三方供应商配置，使用模拟数据](docs/light.png)

## 开始使用

需要 Windows x64、.NET Framework 4.8 或更新版本，以及能通过 OpenAI 发布者签名校验的 [Codex CLI](https://developers.openai.com/codex/cli/)。无需管理员权限。下载后可用 `Get-FileHash .\CodexSwitch.exe -Algorithm SHA256` 核对文件，也可从源码自行构建。

1. 双击 `CodexSwitch.exe`，在「本机环境」确认检测到的安装和配置路径。
2. 在左侧选一个供应商，按下表完成首次设置。模型、推理强度和上下文窗口可留空。
3. 选择工作目录，点击「启动 Codex」。切换供应商再启动，新旧窗口可以同时运行。

| 模式 | 首次设置 |
| --- | --- |
| ChatGPT | 点击「登录 ChatGPT」，按官方 CLI 和浏览器的指引操作。返回后会刷新认证文件状态，该状态不代表令牌一定有效 |
| OpenAI API | 填入官方 API Key 并保存。地址固定为 `https://api.openai.com/v1` |
| 第三方中转站 | 点击「添加中转站」，填写 HTTPS Base URL 和该站专用密钥。服务需支持 Responses API |

首次启动时，程序可以识别已有 Aizex 配置的常见单行字段。不会运行或复制外部认证命令。若识别到模板，请确认地址并单独填写该站密钥。所有界面截图均使用模拟数据。

<details>
<summary>查看深色模式和 ChatGPT 登录入口</summary>

![深色模式的 ChatGPT 配置](docs/chat.png)

</details>

## 切换会影响哪些内容

- 选择只影响从管理器新启动的 CLI。现有窗口保持原配置，同一供应商的窗口共享该项历史。内置一个 ChatGPT 账号环境和一个官方 API 环境，可以添加多个中转站。
- 原始配置、会话、MCP、Skills 和插件留在原位置。桌面版提供原环境启动入口，IDE 扩展仅检测常用安装目录。
- 支持深色模式、系统托盘、带时间戳的备份和回滚。应用数据存放在 `%LOCALAPPDATA%\CodexSwitch`。移出中转站会保留其历史和加密密钥版本，以便恢复。

## 使用密钥前请注意

管理器使用 Windows DPAPI 按当前用户加密 API Key。启动时，目标 CLI 通过自己的进程环境接收所选密钥。ChatGPT 登录文件由官方客户端维护。配置隔离无法防范同一 Windows 用户权限下的恶意程序，也不会隔离共享项目文件。

请仅使用可信服务和项目。**不要将官方账号令牌或 OpenAI API Key 填入第三方中转站。** 提交问题时，请移除密钥、认证链接、配置内容和个人路径。

## 从源码构建

在仓库根目录打开 PowerShell。构建脚本使用 Windows 自带的 .NET Framework 64 位 C# 编译器，无需下载 NuGet 包。图标已包含在源码中，仅重新生成图标时需要 Python 和 Pillow。

```powershell
.\Source\build.ps1 -OutDir .\build
.\build\CodexSwitch.exe
```

运行集成测试需要已安装兼容的 Codex CLI。测试使用独立的临时配置，不要求登录。

```powershell
.\Source\build.ps1 -Test -OutDir .\build
Push-Location .\build
try { .\Tests.exe } finally { Pop-Location }
```

## 许可证

[MIT](LICENSE) © 2026 Camus-In-The-Blue-Sky
