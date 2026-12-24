# 项目结构

本仓库是 Windows x64 Codex 插件，通过技能判断制作意图、经命令行调用本机程序，复用官方 Speech CLI 完成音频生成。

## 入口和分层

| 文件 | 职责 |
|---|---|
| `.codex-plugin/plugin.json` | 插件标识、版本、技能目录及配置入口 |
| `.agents/plugins/marketplace.json` | 供本地或仓库插件市场发现本插件 |
| `skills/doubao-audio/SKILL.md` | 自然语言触发、排除条件、配置与生成工作流 |
| `skills/doubao-audio/agents/openai.yaml` | 技能展示及隐式触发设置 |
| `skills/doubao-audio/references/runtime.md` | 命令限制及密钥边界 |
| `src/DoubaoAudio/DoubaoAudio.csproj` | Windows .NET 10 程序项目 |
| `src/DoubaoAudio/Program.cs` | 命令入口、固定 JSON 结果、取消与登录窗口后继续原任务 |
| `src/DoubaoAudio/GenerateRequest.cs` | 请求结构、有序参考素材、嵌套未知/重复字段和输出路径验证 |
| `src/DoubaoAudio/MediaReference.cs` | 素材来源/数量/大小校验、本地文件读锁与摘要、音频 Base64 转换 |
| `src/DoubaoAudio/MediaLogin.cs` | 官方登录状态与过期检查、可取消的 SSO 登录进程 |
| `src/DoubaoAudio/KeyStore.cs` | CurrentUser DPAPI、原子保存、本机删除 |
| `src/DoubaoAudio/SettingsForm.cs` | 原生密钥配置、云登录、取消、可读结果与继续任务 |
| `src/DoubaoAudio/SpeechRunner.cs` | 固定官方程序校验、子进程隔离、单次运行、输出恢复 |
| `src/DoubaoAudio/RetryPolicy.cs` | 不含密钥的长期补做选择、每段 2 次与整项 5 次额外提交上限 |
| `src/DoubaoAudio/AudioJob.cs` | 有序任务清单、互斥锁、持久化进度、限次补做、取消／暂停与完整段落检查 |
| `src/DoubaoAudio/AudioArtifact.cs` | WAV／MP3 基本容器检查、产物摘要核对与不覆盖的本地恢复 |
| `src/DoubaoAudio/ServiceFailure.cs` | 限长读取第三方输出，仅提取固定错误分类，不转发原文 |

## 构建、测试和文档

| 文件 | 职责 |
|---|---|
| `Directory.Build.props` | 公共框架、版本、严格编译及关闭调试符号 |
| `dependencies/speech-cli.json` | 官方依赖版本、下载源与固定哈希 |
| `scripts/build.ps1` | 自包含构建、依赖下载校验、许可提取 |
| `scripts/verify.ps1` | 检查公开文件边界、逐文件结构文档、离线测试与官方无联网预览 |
| `scripts/package.ps1` | 精确文件白名单生成绿色目录、版本与 PDB 检查；可选下载 ZIP 逐文件校验，摘要保存在 artifacts |
| `scripts/publish.ps1` | 主分支与提交核对、版本保护、下载校验、草稿附件检查后发布 GitHub Release |
| `tests/Publish.Tests.ps1` | 不联网模拟发布、重跑、旧提交、同版本变更、冲突标签与不完整附件 |
| `tests/DoubaoAudio.Tests/DoubaoAudio.Tests.csproj` | 无额外测试依赖的 Windows 测试程序 |
| `tests/DoubaoAudio.Tests/Program.cs` | 假执行器、密钥与失败路径测试、LayoutTests |
| `tests/DoubaoAudio.Tests/JobTests.cs` | 长期选择、补做上限、续做、取消、永久错误与本地产物恢复回归 |
| `tests/DoubaoAudio.Tests/ReferenceTests.cs` | 参考素材边界、提交顺序、内容变化拒绝、旧任务兼容与临时文件清理 |
| `tests/DoubaoAudio.Tests/LoginTests.cs` | 登录替身、过期/失败/取消、任务续做与窗口行为回归 |
| `tests/trigger-cases.json` | 合成的自然语言触发、参考素材、登录续做与补做案例 |
| `.github/workflows/ci.yml` | Windows 构建验证、下载附件保存、主分支自动正式发布；拉取请求不发布 |
| `.gitignore` | 排除构建缓存、运行程序、发布包和本机配置 |
| `README.md` | 安装、配置、开发、验证范围 |
| `LICENSE` | 插件 MIT 许可 |
| `THIRD_PARTY_NOTICES.md` | 上游分发许可和来源说明 |
| `docs/SECURITY.md` | 密钥保护范围、调用数据流、计费与恢复限制 |
| `docs/INSTALL.md` | 可转发给智能体的安装指令、正式包下载校验、插件注册与只读验收 |
| `docs/VALIDATION.md` | 验证命令、覆盖范围与离线测试的边界 |
| `docs/STRUCTURE.md` | 本文；由 verify.ps1 对源码文件列表验证 |

## 数据流

用户制作意图 → SKILL.md 的完整分段清单 → 任务 JSON → Program / AudioJob / RetryPolicy → GenerateRequest / SpeechRunner → 官方 Speech CLI → 火山引擎 → AudioArtifact 校验 → 本机音频路径。旧 generate 命令保留单次调用兼容性。

AudioJob 在任务旁持有互斥锁，原子更新 .progress.json；提交前保存次数，未知状态不退回未提交。成功产物按摘要复用，缺段始终返回 incomplete。每段最多额外 2 次、整项额外 5 次；暂停／取消只有明确 resume 才继续，并且不重置次数。原任务或已完成文件改变时拒绝续做。.work 保存可恢复音频，当前仅恢复本地文件；合并、台词与听感检查由技能和上层工具完成。

每段可选 references 数组，每项恰好包含 audioFile/audioUrl/videoFile/videoUrl 中的一个来源，最多 6 段音频和 1 段视频。本地音频转为 Base64 随请求提交；本地视频由官方 CLI 上传，HTTPS 素材链接交给服务端读取。运行期间本地文件持有读锁，任务指纹包含内容摘要；临时素材清单在调用结束后清理。省略 references 的旧文本任务保持指纹与次数兼容。

本地视频提交前检查官方 SSO 状态；未登录或过期时持久化暂停状态并显示配置窗口，不增加提交次数。只有点击登录按钮才运行官方登录，成功后按继续任务恢复原清单，每次命令最多自动显示一次窗口。关闭窗口会先取消登录工具，结果不会触发迟到的续做。官方 CLI 管理云身份凭据，插件不解析凭据文件。

密钥流独立：原生 SettingsForm → KeyStore / DPAPI 文件；生成时 KeyStore → 进程内解密 → 仅官方子进程环境。模型不参与读取原值。底层 stdout/stderr 仅限长在内存分类，不转发原文；若文件保存失败则保留音频。retry-policy.json 只保存未知结果是否补做，状态查询和设置不解密密钥。

`runtime` 是构建输出，`artifacts` 是下载、测试、打包缓存和校验资料，`releases` 是绿色交付目录，`bin`/`obj` 是 .NET 中间产物，均不纳入 Git。绿色目录只含运行程序、插件发现/技能文件和许可证；源码、开发文档与用户数据不进入运行目录。

发布数据流：main 提交 → package.ps1 -Archive → 绿色目录与经过逐文件校验的 ZIP / SHA-256 → Actions 构建产物 → publish.ps1 → GitHub Release 草稿 → 附件数量、大小与摘要检查 → 最新正式版。构建任务只读仓库，发布任务仅在官方仓库主分支使用 contents: write。已发布版本不覆盖，应用或包内容变化必须递增版本。安装指令每次从 releases/latest 取正式版本并核对本机实际程序版本。

## 验证方法

首次 `scripts/build.ps1`，随后 `scripts/verify.ps1`。结构检查枚举全部非生成源码文件，要求每个路径出现在本文，避免代码改动漏更新结构文档。每次发布执行 `scripts/package.ps1`，完成离线测试和 PDB 检查。线上模型质量、意图路由和实际屏幕阅读器行为不得用离线通过替代。

下载包验证执行 `scripts/package.ps1 -Archive`，再运行 `tests/Publish.Tests.ps1`；发布测试替换 Git 与 GitHub 命令，不进行真实请求。云端使用同一组脚本，构建或验证失败时不进入发布任务。
