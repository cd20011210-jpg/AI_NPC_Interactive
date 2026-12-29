# AI NPC Interactive

一个 Unity 交互 NPC 演示工程，包含流式文字对话、上下文记忆、可取消请求、受限角色动作，以及可选的语音输入和语音播报。工程内含一个无需额外美术资源即可运行的 Nova NPC 场景，并使用本地 Node.js 服务代理模型和语音服务请求。

> 当前仓库是可打开运行的 Unity 示例工程，不是可通过 Unity Package Manager 直接安装的独立 UPM 包。

## 功能

- 通过本地代理连接 DeepSeek，使用 SSE 流式显示回复。
- 保留有限长度的当前会话上下文；清空对话或离开场景时清除内存中的记录并取消请求。
- NPC 可执行 `idle`、`wave`、`nod`、`point_left`、`point_right` 动作，并切换 `calm`、`happy`、`curious`、`concerned` 表情状态。
- 可选接入兼容 OpenAI Audio Transcriptions 与 Audio Speech 接口的语音服务。
- Unity 编辑器菜单可创建或修复演示场景。

## 环境要求

- Unity **6000.6.0f1**（项目当前使用版本；Unity 6 系列）。
- Node.js 20 或更高版本。
- DeepSeek API Key。语音服务为可选项。

Backend 使用 Node.js 内置模块，不需要安装 npm 依赖。

## 快速开始

1. 克隆或下载仓库，在 `Backend` 目录复制 `.env.example` 为 `.env`。PowerShell 命令：

   ```powershell
   Copy-Item .env.example .env
   ```

2. 编辑 `Backend/.env`，填写 `DEEPSEEK_API_KEY`。不要把真实密钥写进 Unity 资源或提交到 Git。

3. 在 `Backend` 目录启动代理：

   ```powershell
   npm start
   ```

   默认监听 `http://127.0.0.1:4317`。保持终端和代理进程运行。

4. 用 Unity Hub 打开仓库根目录，等待导入完成。

5. 在 Unity 菜单选择 **AI NPC > Create or Repair Demo Scene**，然后打开 `Assets/AI_NPC_Interactive/Scenes/NpcDemo.unity` 并按 Play。

6. 在对话面板输入消息。代理默认模型为 `deepseek-flash`，地址和模型可在 `Assets/AI_NPC_Interactive/Config/NpcRuntimeConfig.asset` 中修改。

演示场景会在运行时创建灯光、地面、Nova 角色和聊天界面。无需 TextMeshPro、UniTask 或其他第三方 Unity 插件。

## 可选语音配置

语音输入和语音播报分别需要兼容 OpenAI Audio Transcriptions 与 Audio Speech 格式的服务。将服务商提供的地址、密钥和模型写入 `Backend/.env`，再重启代理：

```dotenv
STT_BASE_URL=https://your-provider.example/v1/audio/transcriptions
STT_API_KEY=your-speech-recognition-key
STT_MODEL=whisper-1
TTS_BASE_URL=https://your-provider.example/v1/audio/speech
TTS_API_KEY=your-speech-synthesis-key
TTS_MODEL=tts-1
TTS_VOICE=alloy
```

服务地址应使用服务商提供的兼容接口。配置成功后，NPC 面板会从 `/health` 检查语音功能是否可用。点击 **语音输入** 开始录音，再点击一次停止并识别；录音时长可在 `NpcRuntimeConfig` 调整。识别结果作为用户消息发送，NPC 回复会显示在面板并通过 TTS 播放。

## 配置说明

### Backend 环境变量

| 变量 | 用途 | 默认值 |
| --- | --- | --- |
| `DEEPSEEK_API_KEY` | DeepSeek API 密钥 | 必填 |
| `DEEPSEEK_BASE_URL` | DeepSeek API 地址 | `https://api.deepseek.com` |
| `ALLOWED_MODELS` | 允许请求的模型，逗号分隔 | `deepseek-flash,deepseek-v4-pro` |
| `HOST` | 代理监听地址 | `127.0.0.1` |
| `PORT` | 代理端口 | `4317` |
| `NPC_ACCESS_TOKEN` | 代理访问令牌 | 空（本机访问时可留空） |
| `CORS_ORIGIN` | 允许的浏览器来源 | `http://localhost:3000` |
| `STT_*`、`TTS_*` | 可选语音服务设置 | 空（关闭对应功能） |

完整示例见 [`Backend/.env.example`](Backend/.env.example)。

### Unity 运行时配置

`NpcRuntimeConfig.asset` 可调整代理地址、模型、回复 token 上限、上下文消息数量、请求超时、系统提示词、语音模型和最大录音时长。`proxyAccessToken` 仅用于受信任的本地开发或局域网代理访问，不能作为公开发行客户端中的长期共享凭据。

## 安全与数据处理

- DeepSeek、STT 和 TTS 服务密钥只应放在运行代理的机器上的 `Backend/.env`。该文件由 Git 忽略规则排除；提交前仍应检查 Git 暂存区和提交历史。
- 默认只监听本机地址。若要让局域网设备连接，设置 `HOST=0.0.0.0` 并设置强随机 `NPC_ACCESS_TOKEN`，同时在 Unity 配置中填写相同令牌。客户端内的令牌仍可被提取，因此不要把共享令牌当作公开服务的用户认证方案。
- 代理对模型名称、请求大小、并发数、请求频率及 NPC 动作参数做了限制。角色动作仅作用于演示 NPC。
- 聊天记录只保存在 Unity 运行时内存中。录音不会写入磁盘；音频会发送到配置的 STT 服务，文字消息会发送到 DeepSeek，播报文本会发送到配置的 TTS 服务。各服务商会按自己的条款处理收到的数据。
- 如果此前曾将真实 API Key 或令牌提交到公开仓库，请先在服务商侧撤销并重新生成，再清理 Git 历史；仅删除当前文件不能移除历史中的密钥。

Android 模拟器通常可用 `http://10.0.2.2:4317` 访问开发机代理。真机需使用开发机局域网地址，并按上面的方法配置监听地址和令牌。公开部署还需要 HTTPS、正式的用户认证和服务端限流。WebGL 的 SSE、麦克风权限和跨域行为取决于浏览器及部署配置；当前演示主要面向 Unity Editor 和桌面平台。

## 目录结构

```text
Assets/AI_NPC_Interactive/Runtime/   对话、网络、语音、角色动作和演示 UI
Assets/AI_NPC_Interactive/Editor/    Unity 菜单与演示场景生成器
Assets/AI_NPC_Interactive/Config/    Unity 运行时配置资产
Assets/AI_NPC_Interactive/Scenes/    演示场景
Backend/                             Node.js 本地代理与环境变量示例
Packages/                            Unity 项目包清单
ProjectSettings/                     Unity 项目设置
```

## 发布说明

- 仓库应包含 Unity 资源的 `.meta` 文件；不要删除它们，否则 Unity 资源 GUID 会变化。
- 上传前先检查忽略规则和暂存内容，确保没有 `Backend/.env`、构建产物或编辑器缓存。
- 当前仓库没有 `LICENSE` 文件。公开前请添加你选择的许可证，并确认代码、示例资源及引用内容都允许按该许可证发布。
- README 提到的 DeepSeek-Unity 仅作为接口分层和流式聊天设计思路的参考；如保留该致谢，建议在仓库中补充具体来源和适用的第三方许可信息。
