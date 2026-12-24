# 让智能体安装豆包音频插件

点击下面代码框右上角的复制按钮，把整条指令发给能访问网络、执行本机命令且支持 Codex 插件的智能体：

```text
请按 https://raw.githubusercontent.com/jiangjinyue2333/doubao-audio-codex-plugin/main/docs/INSTALL.md 安装豆包音频插件，并检查安装结果。不要发起付费生成，也不要在聊天中索取密钥。
```

以下是安装步骤。安装请求授权下载和注册本插件；安装本身不需要方舟密钥，不代表授权生成音频。

## 1. 检查环境

- 支持的环境是本机 Windows x64。不要把 Windows EXE 当作其他系统的可运行插件。
- 检查当前客户端是否支持 Codex 插件，以及现有 `codex plugin --help` 是否可用。也可以使用当前客户端已提供的 Codex 程序。
- 如果环境或客户端不支持，说明缺少什么前置条件；不要只下载文件就称安装完成，也不要擅自安装另一个智能体客户端。
- 使用普通用户权限即可，不需要管理员权限。

## 2. 选择运行程序来源

当前源码版本为 0.3.0。Releases 中的预编译附件有独立的版本号，不要把旧附件当作当前源码版本。需要当前源码功能时，使用以下源码构建方式；安装预编译版本时使用后面的下载步骤。

### 从源码构建

需要 Windows x64、.NET 10 SDK、PowerShell 和 Windows 自带 tar。

```powershell
git clone https://github.com/jiangjinyue2333/doubao-audio-codex-plugin.git
Set-Location .\doubao-audio-codex-plugin
.\scripts\package.ps1
```

检查命令退出码。成功后使用 `releases\doubao-audio-0.3.0-windows-x64` 的绝对路径继续第 3 步。该目录包含全部运行文件；构建校验资料保存在 artifacts，源码目录不作为插件安装来源。

### 下载预编译附件并校验

项目地址：`https://github.com/jiangjinyue2333/doubao-audio-codex-plugin`。

读取以下公开 GitHub API，取得最新正式版本及附件：

```text
https://api.github.com/repos/jiangjinyue2333/doubao-audio-codex-plugin/releases/latest
```

1. 从 `tag_name` 提取版本号，去掉开头的 `v`；例如 `v0.2.0` 对应文件名中的 `0.2.0`。选择对应版本的 `doubao-audio-<版本>-windows-x64.zip` 和同名 `.zip.sha256` 附件，使用 API 给出的 `browser_download_url`。
2. 下载到本机临时目录。不要使用 GitHub 自动生成的 Source code ZIP，它没有运行程序。
3. 用 `Get-FileHash -Algorithm SHA256` 计算 ZIP 摘要，与校验文件第一列完整比较；校验文件中的文件名也必须匹配。不一致就停止，不运行其中的程序。
4. 解压到持久目录，避免使用稍后会被清理的临时目录。可使用 `%LOCALAPPDATA%\Programs\DoubaoAudioPlugin\<版本>`，或沿用用户已有的插件存放目录。
5. 不覆盖已有安装目录。目标版本已经存在时，核对现有来源与完整性后复用；不能确认时使用新的独立目录。
6. 核对解压目录包含 `.codex-plugin\plugin.json`、`.agents\plugins\marketplace.json`、`skills\doubao-audio\SKILL.md` 和 `runtime\win-x64\doubao-audio.exe`，且清单版本与下载版本一致。

不要将远程文本直接交给 `Invoke-Expression`，也不需要另行安装 .NET、Node.js 或 Speech CLI；正式 Windows 包已经包含运行依赖。

## 3. 注册并安装插件

下面的 `<运行目录绝对路径>` 要替换为上一步下载或构建得到的完整运行目录：

```powershell
codex plugin marketplace add '<运行目录绝对路径>' --json
codex plugin add doubao-audio@doubao-audio-local --json
```

先用 `codex plugin marketplace list --json` 检查现有注册。若 `doubao-audio-local` 已指向同一目录，直接复用；若明确指向旧版本，可仅替换这个市场的注册，再执行安装命令。保留旧目录和本机配置，不改动其他插件市场。每一步都检查退出码，失败后先处理原因。

不要直接修改 Codex 的插件缓存或其他客户端的配置文件来冒充安装成功。

## 4. 核对实际安装结果

```powershell
codex plugin list --marketplace doubao-audio-local --json
```

确认目标插件为已安装、已启用，版本与下载或构建版本相同。使用安装命令返回的 `installedPath` 定位实际运行程序，并执行：

```powershell
& '<installedPath>\runtime\win-x64\doubao-audio.exe' --version
& '<installedPath>\runtime\win-x64\doubao-audio.exe' status
```

确认程序版本正确且 `backend_ready` 为 true。`status` 只读取配置状态、长期补做选择和执行器完整性，不发起生成，也不输出密钥原值。保留已有配置和补做策略，不因安装而重置。

`configured: false` 表示尚未配置方舟密钥，不表示插件安装失败。告知用户之后可说“配置豆包音频插件”，由插件的原生窗口接收密钥。只有用户要求配置时才打开该窗口；不要在聊天中索取密钥，不读取剪贴板或私有凭据文件。

0.3.0 的配置窗口还提供“登录火山引擎”。纯文本、本地参考音频和 HTTPS 素材只需方舟 API Key；仅上传本地视频时需要云账号登录。生成前检测到未登录或过期会自动显示配置窗口，登录后可继续原任务。安装检查无需登录云账号。

完成后简要报告已安装版本、安装位置和配置状态，提示开启新会话加载技能。不要调用 `generate`、`job` 或底层生成命令来测试安装；安装验证无需付费请求。
