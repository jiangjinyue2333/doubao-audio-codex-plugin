# 项目结构

版本：0.4.2。Windows x64 Codex 插件通过技能理解制作意图，调用本机程序及官方 Speech CLI 制作音频。

## 插件入口

| 文件 | 职责 |
| --- | --- |
| `.codex-plugin/plugin.json` | 插件标识、版本、技能与配置入口 |
| `.agents/plugins/marketplace.json` | 本地插件市场发现清单 |
| `skills/doubao-audio/SKILL.md` | 制作意图、模型选择、配置、分段和续做流程 |
| `skills/doubao-audio/agents/openai.yaml` | 技能展示与隐式调用设置 |
| `skills/doubao-audio/references/runtime.md` | 命令参数、接口、素材限制和数据处理说明 |

## 运行程序

| 文件 | 职责 |
| --- | --- |
| `src/DoubaoAudio/DoubaoAudio.csproj` | .NET 10 Windows 程序工程 |
| `src/DoubaoAudio/Program.cs` | 命令入口、版本、配置状态和单次密钥来源选择 |
| `src/DoubaoAudio/GenerateRequest.cs` | 两种模型映射、请求字段、提示词与输出路径校验 |
| `src/DoubaoAudio/MediaReference.cs` | 素材类型、数量、大小、来源、文件读锁与内容摘要 |
| `src/DoubaoAudio/MediaLogin.cs` | 官方登录状态、过期检查与可取消的登录流程 |
| `src/DoubaoAudio/KeyStore.cs` | 两种接口的当前用户 DPAPI 存储、原子保存和本机删除 |
| `src/DoubaoAudio/SettingsForm.cs` | 对应模型的原生配置窗口、官方登录及任务继续 |
| `src/DoubaoAudio/SpeechRunner.cs` | 官方执行器完整性校验、接口参数、密钥隔离与产物恢复 |
| `src/DoubaoAudio/RetryPolicy.cs` | 长期补做策略及每段、整项额外提交上限 |
| `src/DoubaoAudio/AudioJob.cs` | 有序分段、模型保持、互斥锁、持久化进度和限次续做 |
| `src/DoubaoAudio/AudioArtifact.cs` | WAV/MP3 基本容器检查、摘要核对和本地文件恢复 |
| `src/DoubaoAudio/ServiceFailure.cs` | 第三方输出限长读取与固定错误分类 |

## 构建与文档

| 文件 | 职责 |
| --- | --- |
| `Directory.Build.props` | 框架、版本、严格编译和无调试符号输出 |
| `dependencies/speech-cli.json` | 官方依赖版本、下载地址和固定摘要 |
| `scripts/build.ps1` | 自包含构建、依赖下载与校验、许可提取 |
| `scripts/verify.ps1` | 源码结构、JSON 清单、运行版本和官方执行器摘要核对 |
| `scripts/package.ps1` | 精确文件白名单打包、PDB 排除、ZIP 逐文件摘要核对 |
| `scripts/publish.ps1` | 主分支与提交核对、版本保护、草稿附件校验与 Release 发布 |
| `.github/workflows/ci.yml` | Windows 构建、附件保存和主分支自动发布 |
| `.gitignore` | 构建、运行目录和本地数据的 Git 排除规则 |
| `README.md` | 功能、使用、安装与源码构建 |
| `docs/INSTALL.md` | 下载校验、插件注册和实际版本核对 |
| `docs/SECURITY.md` | 密钥、接口调用、素材和本地任务数据的处理 |
| `docs/STRUCTURE.md` | 本文，逐文件记录模块职责 |
| `LICENSE` | 插件 MIT 许可 |
| `THIRD_PARTY_NOTICES.md` | 第三方分发许可与来源 |

## 数据流

制作请求 → 技能中的有序清单 → Program / AudioJob → GenerateRequest / SpeechRunner → 官方 Speech CLI → 对应云接口 → AudioArtifact → 本机音频。

每段默认 1.5，可明确选 1.0。任务开始后固定模型、素材摘要和提交次数；续做不切换模型、不重置次数。1.5 使用方舟接口，1.0 使用豆包语音接口，密钥分别保存。命令中的 `--key-from` 只选择本次使用的已有密钥，不复制配置、不改变接口。

配置和焦点移动不读取旧密钥或启动登录。登录由按钮触发；只有明确制作中包含本地视频时才检查官方登录状态。登录缺失或过期会保留进度，待窗口中的继续操作恢复同一任务。

任务旁的 `.progress.json` 原子保存进度，`.lock` 防止并发运行，`.work` 保留可恢复产物。已完成文件按摘要复用，缺段返回未完成。云端结果不明时按长期策略暂停或限次补做；当前恢复仅支持本地文件。
