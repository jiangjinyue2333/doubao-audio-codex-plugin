# 豆包音频生成插件

豆包音频生成插件让 Windows 版 Codex 使用自然语言完成配音、音效和分段音频制作。当前版本 **0.4.2**，默认使用 Doubao Seed Audio 1.5，也可明确选择 1.0。

[下载最新版本](https://github.com/jiangjinyue2333/doubao-audio-codex-plugin/releases/latest) · [安装说明](docs/INSTALL.md) · [反馈问题](https://github.com/jiangjinyue2333/doubao-audio-codex-plugin/issues)

## 功能

- 描述台词、音色、情绪、语速或声音场景，直接制作配音和音效。
- 参考音频音色制作声音；1.5 还支持参考视频及音视频组合。
- 长文本按有序清单分段制作，保存进度、复用成功段落并限次补做。
- 两个版本分别配置服务密钥，使用 Windows 当前用户加密保存。
- 原生配置窗口支持键盘操作；1.5 提供本地视频上传所需的官方网页登录。
- Windows x64 插件包自带运行依赖，无需另外安装 .NET、Node.js 或 Speech CLI。

例如：

> 给这段文字配一个温柔自然的女声，语速稍慢。

> 做一段雨滴敲打窗户的音效，大约十秒钟。

> 用豆包音频 1.0 为这段台词配音。

每项制作及其分段、补做和续做保持原来选择的版本。缺少配置、请求失败或额度不足时会暂停，不会自动切换模型。

## 模型与参考素材

| 项目 | 1.5 | 1.0 |
| --- | --- | --- |
| 接口 | 火山方舟 | 豆包语音 |
| 完整模型 ID | `doubao-seed-audio-1-5-261128` | `seed-audio-1.0` |
| 每段完整提示词 | 最多 10000 个 UTF-16 代码单元 | 最多 3000 个 UTF-16 代码单元 |
| 每段输出 | 最长 6 分钟 | 最长 2 分钟 |
| 参考音频 | 最多 6 段，每段 15 MB，2 至 30 秒，总计不超过 180 秒 | 最多 3 段，每段 10 MB，最长 30 秒 |
| 参考视频 | 最多 1 段，200 MB，4 至 360 秒 | 不支持 |

音频支持 WAV/MP3，视频支持 MP4/MOV，素材来源可以是本机文件或可直接访问的 HTTPS 链接。输出为 WAV/MP3，不自动把音轨合回视频。素材时长和编码由服务端校验；音色、时长和表达效果仍取决于模型。

纯文本、本地参考音频及 HTTPS 素材使用对应服务的 API Key。本地音频以 Base64 提交；1.5 的本地视频由官方工具上传至私有 TOS，因此还需要火山引擎云账户登录。登录缺失或过期时，会显示配置窗口，登录完成后可继续原任务。

## 安装与更新

把下面的指令发给支持 Codex 插件、能访问网络并执行本机命令的智能体：

```text
请按 https://raw.githubusercontent.com/jiangjinyue2333/doubao-audio-codex-plugin/main/docs/INSTALL.md 将豆包音频插件安装或更新到最新正式版，保留已有配置，并核对实际运行版本。不要发起付费生成，也不要在聊天中索取密钥。
```

也可以手动安装：

1. 在 [Releases](https://github.com/jiangjinyue2333/doubao-audio-codex-plugin/releases/latest) 下载 Windows ZIP 和同名 `.sha256`，核对 SHA-256 后解压到固定目录。
2. 将解压目录添加到 Codex 本地插件市场，例如 `codex plugin marketplace add 'D:\Plugins\doubao-audio'`。
3. 安装并启用“豆包音频生成”，开启新会话加载技能。Codex CLI 可使用 `/plugins`。
4. 说“配置豆包音频插件”，在原生窗口中输入自己的密钥。配置 1.0 时明确说明版本。

配置命令也可以直接运行：

```powershell
& 'D:\Plugins\doubao-audio\runtime\win-x64\doubao-audio.exe' configure --model 1.5
```

配置 1.0 时将最后的版本改为 `1.0`。保存状态不代表远端权限或额度；密钥必须获得相应服务授权。两处密钥可以相同，但程序不会自动复制或尝试另一接口的密钥。明确要求某次任务共用已保存密钥时，可通过 `--key-from 1.5` 或 `--key-from 1.0` 指定来源，模型和接口保持原选择。

密钥只在插件窗口填写，不需要发送到聊天。窗口不回填已有密钥，移除操作只删除本机保存值。安装和配置本身不生成音频。GitHub 自动生成的 Source code ZIP 不包含运行程序，普通用户请下载 Windows 插件包。

## 分段、补做与费用

新任务使用 `job --request <任务 JSON>`，中断后沿用同一清单和进度。主动取消或权限、额度问题解决后，通过 `resume --request <同一任务 JSON>` 继续。每段最多额外提交 2 次，整项最多额外提交 5 次，续做不重置次数。

结果不明时默认暂停。选择 `retry-policy --unknown retry` 后，允许限次补做未知结果，可能重复计费；使用 `pause` 可恢复暂停策略。生成费用由对应服务账户承担，插件本身免费。

只有全部段落文件通过完整性检查，任务才返回完成。缺段时保留成功段落并报告未完成；需要单一音频时，由上层按顺序合并。插件能恢复已有完整本地文件，尚不查询云端生成任务或重新下载远端产物。音频容器检查不等于台词和音质检查。

## 从源码构建

需要 Windows x64、PowerShell 7、.NET 10 SDK 和 Windows 自带 tar。构建脚本下载并校验固定版本的官方 Speech CLI 0.1.76，缓存位于 `artifacts`。

```powershell
.\scripts\package.ps1 -Archive
```

脚本构建程序、检查清单和结构文档、核对运行版本及官方执行器摘要，再按精确文件白名单生成运行目录和 ZIP。运行目录位于 `releases\doubao-audio-0.4.2-windows-x64`，ZIP 和 SHA-256 文件位于 `artifacts`。发布包只含运行程序、插件发现与技能文件、许可证，不含 PDB。

只编译可运行 `scripts\build.ps1`；检查已有构建可运行 `scripts\verify.ps1`。源码结构见 [STRUCTURE.md](docs/STRUCTURE.md)，数据和密钥处理见 [SECURITY.md](docs/SECURITY.md)。

推送到 `main` 后，GitHub Actions 构建并发布对应版本的 ZIP 和摘要。发布流程核对提交、版本和附件，已有正式附件不会覆盖；拉取请求只构建。包内容变化时需要同步递增插件清单、工程属性及程序版本。

## 许可与支持范围

插件采用 [MIT 许可证](LICENSE)，第三方组件许可见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。目前支持本地 Windows x64，不支持云端 Codex、Windows ARM64、macOS 或 Linux。

技能按对话理解制作意图。咨询、搜索、编写提示词及引用示例不会直接生成；实际调用前仍需要明确制作内容。问题反馈请提供版本、操作步骤和固定错误码，移除密钥及个人数据。
