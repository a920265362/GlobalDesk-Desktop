# GlobalDesk

在同一个 Windows 窗口管理远程电脑和 Linux 服务器。双击设备卡片后，Windows 电脑打开远程桌面，Linux 服务器打开 SSH 终端和 SFTP 文件区。可以在多个会话和设备主页之间切换。

**[直接下载 Windows 安装包（1.8 RC1，5.2 MB）](https://github.com/a920265362/GlobalDesk-Desktop/releases/download/v1.8.0-rc.1/GlobalDesk_1.8_Setup.exe)**

[备用下载（仓库文件）](https://github.com/a920265362/GlobalDesk-Desktop/raw/refs/heads/main/GlobalDesk_1.8_Setup.exe) · [免安装连接信息工具](https://github.com/a920265362/GlobalDesk-Desktop/releases/download/v1.8.0-rc.1/GlobalDesk_GetInfo.exe) · [本版说明与 SHA-256 校验值](https://github.com/a920265362/GlobalDesk-Desktop/releases/tag/v1.8.0-rc.1)

[全部版本](https://github.com/a920265362/GlobalDesk-Desktop/releases) · [使用许可](LICENSE) · [第三方组件](THIRD-PARTY.md)

![GlobalDesk 设备主页](https://github.com/a920265362/GlobalDesk-Desktop/releases/download/v1.8.0-rc.1/GlobalDesk-home.png)

## 安装

1. 点击上方「直接下载 Windows 安装包」，双击 `GlobalDesk_1.8_Setup.exe` 安装。已有旧版的用户可直接升级，设备数据保存在当前用户的本地目录。
2. 在 Windows 10/11 上使用 .NET Framework 4.8。内嵌 SSH 终端需要 Microsoft Edge WebView2 Runtime。系统 SSH 入口使用 Windows 可选功能中的 OpenSSH 客户端。
3. 启动后点「新建设备」。首次打开时，左下角会显示本机连接信息，之后可展开复制。

## 连接方式

| 使用场景 | 操作 |
| --- | --- |
| Windows 电脑或 Windows Server | 在被连接电脑上启用远程桌面，复制本机连接信息。回到控制端粘贴，填写获准登录的账号与密码。双击卡片打开桌面标签页。Windows 家庭版可通过快速助手接收有人值守的协助。 |
| Linux / VPS | 新建 Linux 服务器，或粘贴一条登录命令，例如 `ssh -p 2222 ops@vps.example.com`。支持直接连接的密码和私钥认证。首次连接需与服务器管理方核对 SHA-256 主机指纹。 |
| 传输文件 | SSH 登录后，右侧显示 SFTP 目录。双击目录进入，选文件可下载，上传按钮可选本地文件。上传遇到同名文件时会提示改名。服务器需要启用 SFTP 子系统。 |
| 无密码但有人在电脑前 | 选择「无密码协助」。双方使用 Windows 快速助手，由受助方输入协助码并确认。 |
| 系统 SSH 代理、跳板或特殊登录流程 | 使用设备详情或标签页中的「系统客户端」。系统 OpenSSH 会读取自己的配置。 |
| 异地或跨国 | 使用双方专用网络中可达的地址或已有的服务器入口。程序沿用现有网络路由。 |

### 会话和凭据

- 顶部「我的设备」返回主页。切换标签保留会话，点标签上的 × 断开该会话。
- 设备列表保存在当前 Windows 用户的 `%LOCALAPPDATA%\GlobalDesk`。RDP 密码由 Windows 凭据管理器管理。选择「记住」后，内嵌 SSH 凭据由当前用户的 Windows DPAPI 保护。SSH 私钥仅记录本机文件路径。
- 连接卡只包含设备名称、地址、端口和账号。便携工具 `GlobalDesk_GetInfo.exe` 可在被连接的 Windows 电脑上运行。
- SSH 终端及文件会话使用选中设备的凭据并校验主机指纹。终端前端随安装包提供，无需加载公共 CDN。设备资料和密码不会随源码发布。

### 终端与远程文件

![GlobalDesk SSH 终端和 SFTP 文件区](https://github.com/a920265362/GlobalDesk-Desktop/releases/download/v1.8.0-rc.1/GlobalDesk-workspace.png)

## 构建与测试

在 Windows 的仓库根目录运行 `./build.ps1`。需要 Visual Studio Build Tools、.NET Framework 4.8 SDK（含 TlbImp）、.NET SDK、Node.js/npm 和 Inno Setup 6。安装程序输出至 `release/GlobalDesk_Setup.exe`。

GitHub Actions 使用 Windows 测试设备编辑、凭据切换、SSH 参数、组件加载及安装卸载，并在 Linux 临时 SSH 服务上检查密钥登录。发布说明列出该版本已实测的路径及仍需实机验证的项目。

## 反馈

提交问题时请注明 GlobalDesk 与 Windows 版本、连接方式和错误文字。示例可使用 `192.0.2.10` 或 `vps.example.com` 等占位地址。请在截图中遮住真实设备资料、密码和私钥。
