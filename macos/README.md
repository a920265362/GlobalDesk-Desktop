# GlobalDesk for macOS / Mac 预览版

独立的 SwiftUI macOS 客户端，与 Windows 版共用项目，但不使用 Windows 专用组件。

- macOS 13 或更新版本；Universal 2（arm64 + x86_64）。
- 设备分组、收藏、最近启动、IP、端口、账号、SSH 私钥路径的本地配置管理。
- SSH 与 SFTP 通过 macOS Terminal 和系统 OpenSSH 启动；RDP 通过系统关联的客户端（例如 Microsoft Windows App）打开。
- 本版不保存密码，不提供内嵌 SSH/RDP/SFTP 会话，与 Windows 版尚未达到功能一致。
- 连接数据保存在当前用户的 Application Support/GlobalDesk/devices.json，不包含密码。使用合法授权、网络可达的设备，首次 SSH 连接核对主机指纹。
- DMG 由 GitHub Actions 生成并检验。当前仅临时 ad-hoc 签名，未获 Apple Developer ID 签名和 notarization；Gatekeeper 可能阻止打开。不要关闭安全保护。
- 安装：从 Releases 选择 macOS 预览版，打开 DMG，将 GlobalDesk.app 拖入 Applications。RDP 需另外安装兼容客户端。

## Build
On macOS with Xcode command line tools: `bash macos/build.sh`.
The workflow verifies a universal binary, mounts the generated disk image, copies the application to an installation directory, tests profile persistence and argument generation, and checks the UI appears. External remote login and Intel hardware operation remain unverified.
