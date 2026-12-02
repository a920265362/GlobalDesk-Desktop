# 第三方组件

GlobalDesk 自有代码采用 MIT 许可证。集成的组件按各自的许可分发。

| 组件 | 用途 | 来源及许可 |
| --- | --- | --- |
| SSH.NET | SSH 终端和 SFTP 客户端 | https://github.com/sshnet/SSH.NET （MIT） |
| xterm.js 和 Fit Addon | 本地终端显示与尺寸适配 | https://github.com/xtermjs/xterm.js （MIT） |
| Microsoft Edge WebView2 SDK | 承载本地终端页面 | https://www.nuget.org/packages/Microsoft.Web.WebView2 （Microsoft WebView2 SDK 条款） |
| Bouncy Castle 与其他 NuGet 依赖 | SSH 加密及框架支持 | 见安装目录 notices 下的包元数据与许可文件 |

Windows 远程桌面控件、系统 OpenSSH 及快速助手由 Windows 提供。安装包内含从本机远程桌面类型库生成的 .NET 互操作元数据。应用不会分发 mstscax.dll 或 Windows 客户端程序。
