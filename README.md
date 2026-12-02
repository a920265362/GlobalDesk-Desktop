# GlobalDesk — Windows RDP, SSH & SFTP Client

**免费的 Windows 远程连接管理器 | Free Windows remote connection manager**

GlobalDesk 将 Windows 远程桌面（RDP）、Linux SSH 终端和 SFTP 文件传输整合到同一个桌面应用中。适合管理家用电脑、办公电脑、Windows Server、Linux 云服务器及 VPS，无需在多个客户端之间反复切换。

GlobalDesk is a Windows desktop client for managing Remote Desktop (RDP), Linux SSH terminals and SFTP file transfers in one tabbed workspace. It is designed for home computers, workstations, Windows Server, cloud servers and VPS administration.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![Windows](https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-blue)](https://github.com/a920265362/GlobalDesk-Desktop/releases)
[![GitHub Releases](https://img.shields.io/github/v/release/a920265362/GlobalDesk-Desktop?include_prereleases&label=Release)](https://github.com/a920265362/GlobalDesk-Desktop/releases)

## 下载 / Download

| 平台 / Platform | 下载 / Download |
| --- | --- |
| Windows x64 | [RC29 EXE](https://github.com/a920265362/GlobalDesk-Desktop/releases/download/v1.8.0-rc.29/GlobalDesk_Setup.exe) |
| macOS 13+ | [macOS 预览版说明 / Preview documentation](macos/README.md) · [Releases](https://github.com/a920265362/GlobalDesk-Desktop/releases) |

macOS 预览版为独立 SwiftUI 客户端，使用外部系统客户端连接；尚不具备 Windows 版的内嵌会话和密码保存功能。Mac DMG 在通过构建与测试后发布。Windows 版本保持独立。

**[下载 Windows 安装包 / Download Windows installer](https://github.com/a920265362/GlobalDesk-Desktop/releases)**

[全部版本](https://github.com/a920265362/GlobalDesk-Desktop/releases) · [使用许可](LICENSE) · [第三方组件](THIRD-PARTY.md)

![GlobalDesk 设备主页（RC1 界面参考）](https://github.com/a920265362/GlobalDesk-Desktop/releases/download/v1.8.0-rc.1/GlobalDesk-home.png)

> 公开发布为候选测试版本（release candidate），请以 Releases 中实际可用的安装包为准。Public builds are release candidates; use the available installer in Releases.

## 核心功能 / Features

| 功能 | Features |
| --- | --- |
| Windows 远程桌面 | Embedded Remote Desktop (RDP) |
| Linux 服务器管理 | SSH terminal with password or private-key authentication |
| 远程文件上传下载 | SFTP file browser, upload and download |
| 多标签会话 | Multiple connection tabs, full-width SSH terminal and device homepage |
| 本地设备分组与收藏 | Editable device groups, favorites and recent connections |
| 本地凭据保护 | Windows Credential Manager and DPAPI |
| 本机连接信息工具 | Portable connection information helper |
| 系统客户端备用入口 | Native Windows RDP and OpenSSH fallback |

适合开发者、运维人员、站长、跨境业务人员，以及需要管理多台电脑或 VPS 的个人用户。GlobalDesk 不是 VPN、内网穿透或无人授权远控服务；连接需要已有网络可达性和合法授权。

## 安装 / Installation

1. 点击上方「直接下载 Windows 安装包」，双击 Releases 中的 EXE 安装。已有旧版的用户可直接升级，设备数据保存在当前用户的本地目录。
2. 在 64 位 Windows 10/11 上使用 .NET Framework 4.8。内嵌 SSH 终端需要 Microsoft Edge WebView2 Runtime。系统 SSH 入口使用 Windows 可选功能中的 OpenSSH 客户端。
3. 启动后点「新建设备」。首次打开时，左下角会显示本机连接信息，之后可展开复制。

## 连接方式

| 使用场景 | 操作 |
| --- | --- |
| Windows 电脑或 Windows Server | 在被连接电脑上启用远程桌面，复制本机连接信息。回到控制端粘贴，填写获准登录的账号与密码。双击卡片打开桌面标签页。Windows 家庭版可通过快速助手接收有人值守的协助。 |
| Linux / VPS | 新建 Linux 服务器，或粘贴一条登录命令，例如 `ssh -p 2222 ops@vps.example.com`。支持直接连接的密码和私钥认证。首次连接需与服务器管理方核对 SHA-256 主机指纹。 |
| 传输文件 | SSH 登录后，点击「文件管理」展开 SFTP 目录。双击目录进入，选文件可下载，上传按钮可选本地文件。上传遇到同名文件时会提示改名。服务器需要启用 SFTP 子系统。 |
| 无密码但有人在电脑前 | 选择「无密码协助」。双方使用 Windows 快速助手，由受助方输入协助码并确认。 |
| 系统 SSH 代理、跳板或特殊登录流程 | 使用设备详情或标签页中的「系统客户端」。系统 OpenSSH 会读取自己的配置。 |
| 异地或跨国 | 使用双方专用网络中可达的地址或已有的服务器入口。程序沿用现有网络路由。 |

### 会话和凭据

- 顶部「我的设备」返回主页。切换标签保留会话，点标签上的 × 断开该会话。
- 设备列表保存在当前 Windows 用户的 `%LOCALAPPDATA%\GlobalDesk`。RDP 密码由 Windows 凭据管理器管理。选择「记住」后，内嵌 SSH 凭据由当前用户的 Windows DPAPI 保护。SSH 私钥仅记录本机文件路径。
- 连接卡只包含设备名称、地址、端口和账号。便携工具 `GlobalDesk_GetInfo.exe` 可在被连接的 Windows 电脑上运行。
- SSH 终端及文件会话使用选中设备的凭据并校验主机指纹。终端前端随安装包提供，无需加载公共 CDN。设备资料和密码不会随源码发布。

### 终端与远程文件

![GlobalDesk SSH 终端和 SFTP 文件区（RC1 界面参考）](https://github.com/a920265362/GlobalDesk-Desktop/releases/download/v1.8.0-rc.1/GlobalDesk-workspace.png)

## 构建与测试

在 Windows 的仓库根目录运行 `./build.ps1`。需要 Visual Studio Build Tools、.NET Framework 4.8 SDK（含 TlbImp）、.NET SDK、Node.js/npm 和 Inno Setup 6。安装程序输出至 `release/GlobalDesk_Setup.exe`。

GitHub Actions 使用 Windows 测试设备编辑、凭据切换、SSH 参数、组件加载及安装卸载，并在 Linux 临时 SSH 服务上检查密钥登录。发布说明列出该版本已实测的路径及仍需实机验证的项目。

## 常见问题 / FAQ

**可以替代多个远程连接工具吗？** GlobalDesk 将 RDP、SSH 与 SFTP 集成到一个工作区；对于 SSH 跳板、代理等高级场景，可使用系统客户端，不宣称兼容所有第三方客户端功能。

**需要注册账号或搭建中转服务吗？** 当前连接管理和凭据保存在本机。远程连接使用现有网络路径；跨网络连接仍需可达的服务器地址或自有组网方案。

**SSH 连接失败怎么办？** 检查协议、端口、账号、网络可达性和 WebView2 Runtime；也可用系统 OpenSSH 对照排查。首次连接请核对主机指纹。

**远程桌面无法显示怎么办？** 可使用系统客户端对照连接。请提交 Windows 版本、软件版本及脱敏错误信息，不要提交密码、私钥或真实设备凭据。

## English quick start

1. Download the Windows installer from [Releases](https://github.com/a920265362/GlobalDesk-Desktop/releases). Requires 64-bit Windows 10/11. Install .NET Framework 4.8 and Microsoft Edge WebView2 Runtime if required.
2. Add a Windows RDP device or a Linux SSH server. The target must be reachable and you must have permission to connect.
3. Enter the host, port and account; save credentials locally if needed. Verify the SSH host fingerprint on first connection.
4. Open a connection tab. For Linux, use SFTP to browse and transfer files. For advanced network configurations, try the native system client.
5. Report reproducible problems in [Issues](https://github.com/a920265362/GlobalDesk-Desktop/issues). Never include secrets in bug reports.

## 反馈 / Issues

提交问题时请注明 GlobalDesk 与 Windows 版本、连接方式和错误文字。示例可使用 `192.0.2.10` 或 `vps.example.com` 等占位地址。请在截图中遮住真实设备资料、密码和私钥。
