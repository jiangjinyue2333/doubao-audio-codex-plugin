# 第三方组件

本插件代码按 MIT 许可发布，与火山引擎、字节跳动和 OpenAI 无官方隶属关系。

Windows 发布包包含：

- 火山引擎 Speech CLI 0.1.76，Apache-2.0。来源是官方 npm 包 `@volcengine/speech-cli` 的版本清单及火山引擎下载地址。构建同时校验 npm 包 SHA-512、下载 ZIP SHA-256 和 EXE SHA-256；固定信息见 `dependencies/speech-cli.json`。
- 原始 Speech CLI 许可及其第三方声明位于发布包 `runtime\win-x64\tools\LICENSE` 和 `runtime\win-x64\tools\Third-party software notice.md`，构建时从校验过的官方 npm 包原样提取。
- .NET 10 Windows Desktop Runtime，自包含发布，适用 Microsoft 随运行时分发的许可和第三方声明；构建从实际使用的 NuGet runtime packs 复制到发布包 `runtime\win-x64\licenses`。

Speech CLI 执行器来自官方二进制分发，未在本仓库重新实现或声称拥有其源代码。若更新依赖，必须重新核对许可、官方来源、哈希、参数契约和密钥输出行为。
