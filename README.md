# 豆包音频生成插件

面向本地 Windows Codex 的开源插件，用 **Doubao Seed Audio 1.5** 制作配音和音效。当前为 **0.2.0 / Windows x64**，插件代码采用 MIT 许可。

可以自然说：

- “给这段话配音：你好，欢迎回来。”
- “做个五秒钟的雨声音效。”
- 在同一音频任务中说“换男声”“再来一版”。

不要求出现“生成”二字。搜索现成素材、咨询讨论、仅编写提示词、否定或假设生成，不应调用。技能通过模型理解意图，无法承诺零误触发；测试语料见 `tests/trigger-cases.json`。

## 复制给智能体安装

点击下面代码框右上角的复制按钮，把整条指令发给智能体即可。在支持 Codex 插件的 Windows x64 环境中，有本机命令执行权限的智能体会按[安装说明](docs/INSTALL.md)完成下载、校验、安装和结果检查。

```text
请按 https://raw.githubusercontent.com/jiangjinyue2333/doubao-audio-codex-plugin/main/docs/INSTALL.md 安装豆包音频插件，并检查安装结果。不要发起付费生成，也不要在聊天中索取密钥。
```

安装不需要先填写方舟密钥。配置密钥时使用插件自己的原生窗口。

## 手动安装发布包

1. 从[最新发布页](https://github.com/jiangjinyue2333/doubao-audio-codex-plugin/releases/latest)下载并解压 `doubao-audio-0.2.0-windows-x64.zip` 到固定目录。包内包含运行程序和经过哈希校验的官方执行器，无需安装 .NET 或 Node.js。
2. 使用支持本地插件市场的 Codex 客户端添加解压目录，例如：

   ```powershell
   codex plugin marketplace add 'D:\Plugins\doubao-audio'
   ```

3. 在客户端插件市场选择“豆包音频插件”，安装并启用“豆包音频生成”，然后开启新会话。Codex CLI 可用 `/plugins`。不同客户端的界面与本地插件支持范围可能不同。
4. 说“配置豆包音频插件”。弹出的原生窗口中填写自己的**火山方舟 API Key**，按保存。需要密钥已获所用模型调用权限，并有可用额度。

也可手动打开配置窗口：

```powershell
& 'D:\Plugins\doubao-audio\runtime\win-x64\doubao-audio.exe' configure
```

不要把密钥发给 Codex。它只接收配置状态；原值不会回填到窗口。保存和查看状态均不联网。首次明确生成时尚未配置，技能会先引导配置，再接着完成请求。

本插件使用 `.codex-plugin/plugin.json` 兼容格式及仓库本地 marketplace；没有 MCP 服务或安装钩子，不自动同步其他 Agent 技能。GitHub 的 Source code ZIP 或直接 clone **不包含运行程序**，开发者须先构建再安装；分发给普通用户请使用 Windows 发布包。

## 开发与验证

需要 Windows、.NET 10 SDK、可运行本仓库构建脚本的 PowerShell、Windows 自带 tar；已在 PowerShell 7 验证。构建时下载并校验官方 Speech CLI 0.1.76，下载缓存位于仓库 `artifacts` 中。源码构建可在独立目录或已有工作区下的独立 Git 仓库进行。普通用户运行发布包直接调用 EXE，不依赖 PowerShell 脚本执行策略。

```powershell
.\scripts\build.ps1
.\scripts\verify.ps1
.\scripts\package.ps1
```

`package.ps1` 会构建、验证结构文档、运行离线测试、执行官方 CLI 无联网预览，最后生成 ZIP 与 SHA-256 文件。发布包采用文件白名单，显式排除并再次检查 `*.pdb`。再次发布相同版本不会覆盖旧包。

验证覆盖本机 DPAPI、请求字段和路径验证、子进程密钥传递、第三方输出隔离、超时、文件冲突恢复及配置窗口 LayoutTests。`tests/trigger-cases.json` 是用于真实模型会话的人工验收语料；构建测试不代表模型触发准确率测试。云端计费生成和实际读屏播报需要另行验收。

项目入口、模块职责和数据流见 [结构文档](docs/STRUCTURE.md)，密钥边界见 [安全说明](docs/SECURITY.md)，上游许可见 [第三方声明](THIRD_PARTY_NOTICES.md)。

## 有限补做与完整交付

日常照常提出制作要求，无需每次设置补做次数或逐段批准。临时失败自动限次补做：每段最多额外 2 次，整项任务最多额外 5 次，两个限制同时生效；成功段落复用。任务进度和次数保存到本地，续做不清零。

超时、断连或不能确认结果时，可能已经产生费用。首次默认暂停；明确选择一次“优先补齐，接受可能重复计费”后长期生效。对应设置命令为 `doubao-audio retry-policy --unknown retry`；改回保守计费使用 `pause`。设置对之后启动或续做的任务生效，不需要每次制作重复确认。

技能将全文建立有序清单，通过 `job --request <任务 JSON>` 制作；重启后继续使用同一文件。主动取消、权限或额度问题暂停后，明确执行 `resume --request <同一任务 JSON>` 才继续，仍不重置次数。达到上限保留已完成段落并报告缺段，不能用新文件名绕过上限。旧 `generate --request` 保留单次调用兼容性。

仅当全部段落通过基本文件检查才返回任务完成；需要单一合成文件时，由上层按清单顺序合并并检查。当前可恢复已保留的本地音频，不支持用 1.5 生成 ID 找回云端结果，也没有远端 URL 重下载功能。音频容器检查不代替台词和音质听检。

## 支持范围

- 固定完整模型 ID `doubao-seed-audio-1-5-261128`，避免模型别名解析额外要求云端登录；输出 WAV 或 MP3。
- 文本驱动的配音、音效；暂不包含上传参考素材、克隆音色、视频配音等流程。
- 时长和音色通过提示词描述，不保证模型精确遵循。纯音效的本地参数预览已验证，云端服务结果尚未付费实测。
- 完整提示词最多 10000 个 UTF-16 代码单元，超过时拒绝提交并要求分段，避免服务端截断；段落补做沿用原文和设置。
- 官方执行器内部重试行为尚未审计。本地额外提交次数上限不等于精确金额上限；结果不明后的补做可能重复计费。
- 仅本地 Windows x64；不支持云端 Codex、macOS 或 Linux。Windows ARM64 的兼容运行未验证。

官方模型能力依据：[Seed Audio 1.5](https://docs.volcengine.com/docs/ark/seed-audio-1-5?lang=zh)。配置使用本机 DPAPI 加密；同一用户或管理员仍可能读取运行中的密钥，本方案不构成强隔离。
