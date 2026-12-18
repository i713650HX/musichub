# MusicHub

一个 Windows 桌面音乐播放器：本地曲库播放 + 插件化在线音源。界面风格对标网易云音乐，青蓝主题色，支持浅色 / 深色双模式。

## 特性

- **本地播放**：文件 / 文件夹 / 拖拽导入，元数据、搜索、收藏、播放队列、四种播放模式、状态持久化、断点续播
- **在线音源（插件驱动）**：播放器本身不绑定任何音源；内置一个哔哩哔哩插件（公开视频、仅提取音频，不保留视频文件）。搜索 / 排行榜 / 热门歌单都走插件
- **插件框架**：从本地 DLL 或网络 URL 安装插件；独立子进程 + NamedPipe RPC + IL 安全扫描，插件不直接联网
- **界面**：网易云风格——发现页歌单墙、旋转黑胶唱片播放页、左侧分组导航、细播放条；浅色 / 深色一键切换
- **实用功能**：LRC 歌词、睡眠定时、下载管理、转码（FFmpeg）

## 合规边界

- 不内置抓商业平台曲库的插件；不绕过 VIP / 付费墙 / DRM / 登录限制
- 不注入用户账号 Cookie；只访问公开可访问内容
- 插件只能声明请求，网络由主程序代理并逐跳校验主机白名单
- 一切数据只存本机 `%LOCALAPPDATA%\YoMusicPlayer`，不上传

## 技术栈

C# / .NET 8 / WPF（net8.0-windows），NAudio 2.2.1 + NAudio.Vorbis 1.5.0 + TagLibSharp 2.3.0，FFmpeg 7.1（LGPL 构建，嵌入资源）。

## 从源码构建

前置：Windows + .NET 8 SDK + Visual Studio 2022（含 WPF 工作负载）。

```powershell
# 1. 准备 LGPL FFmpeg 二进制（不在仓库里，见下节）
powershell -File build\fetch-ffmpeg.ps1
powershell -File build\check-ffmpeg-lgpl.ps1

# 2. 构建与测试
dotnet build MusicPlayer.sln -c Release
dotnet test  MusicPlayer.sln -c Release

# 3. 发布自包含单文件
dotnet publish src/MusicPlayer.App/MusicPlayer.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish

# 4. 制作安装包（需要 Inno Setup 6）
ISCC.exe build\MusicHubSetup.iss
```

### 为什么 FFmpeg 二进制不在仓库

GitHub 单文件上限 100 MB，而 `ffmpeg.exe` / `ffprobe.exe` 各约 104 MB，无法直接提交。仓库里保留了它们的 SHA256 校验文件（`src/MusicPlayer.App/Resources/*.sha256`）。`build/fetch-ffmpeg.ps1` 给出获取方式；`build/check-ffmpeg-lgpl.ps1` 会验证：

- 无 `--enable-gpl` / `--enable-nonfree` 标志（LGPL 合规）
- 二进制与校验文件逐字节一致

没有 FFmpeg 时项目仍能编译，只是转码功能不可用（`FfmpegDisabled` 配置）。

## 插件开发

见 [`插件开发说明.txt`](插件开发说明.txt)。内置插件 `src/MusicPlayer.Plugins.Bilibili/` 是完整参考实现。

## 测试

```powershell
dotnet test MusicPlayer.sln -c Release
```

103 个单元测试，覆盖状态持久化、LRC 解析、重定向安全、搜索协议、插件加载等。

## 许可证

本项目采用 **LGPL-3.0**（见 [LICENSE](LICENSE)；LGPL-3.0 引用 GPL-3.0 的条款，全文见 <https://www.gnu.org/licenses/gpl-3.0.txt>）。

第三方组件：
- FFmpeg 7.1 —— LGPL 7.1（见 `src/MusicPlayer.App/Resources/*.sha256`）
- NAudio —— MIT
- NAudio.Vorbis —— MIT
- TagLibSharp —— LGPL 2.1

本项目不内置任何音源内容；插件由用户自行选择安装，使用插件即表示你确认对其内容拥有合法使用权并遵守对应站点条款。
