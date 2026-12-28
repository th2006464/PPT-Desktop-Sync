# 开发与测试

## 运行
下载 Releases 中 PPT-Desktop-Sync.exe（单文件，不含运行时），保存到长期使用的目录后运行。Windows 10 1809+ 与 Windows 11 已随系统提供 .NET Framework 4.7.2 或更高 4.x（[Microsoft 版本对应表](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-and-server)）。无需管理员、Office 或第三方运行时。若系统策略隐藏托盘图标，在通知区 ^ 查找。首次设置 SMB UNC、认证方式、间隔等，保存并开始；启用自启动时保持 EXE 原路径。

安全规则：共享目录只读。现有未由本程序同步的本地文件，以及发生本地修改的文件，始终保留并记录冲突；源文件删除从不删除桌面文件。关闭覆盖选项只会阻止更新已同步的文件，不阻止复制新文件。递归模式保留相对目录。对源或目标下的重解析点保守跳过。测试连接只读取文件目录和可用 PPT 第一个字节。指定账号使用 Windows 独立网络凭据 token，释放 token 后不影响其他会话。身份验证错误暂停自动重试，输入正确凭据后恢复；网络错误指数退避。

## 构建
开发机安装 .NET 8 SDK（仅构建工具，不包含在产物里），运行：
```powershell
dotnet run --project tests/PPTDesktopSync.Tests/PPTDesktopSync.Tests.csproj -c Release
dotnet build src/PPTDesktopSync/PPTDesktopSync.csproj -c Release
```
`src/PPTDesktopSync/bin/Release/net472/PPT-Desktop-Sync.exe` 是交付单文件；生成的 .config 只含框架声明，没有额外依赖。也可运行 scripts/build.ps1 生成 dist/EXE 及 SHA256。

## 验证边界
- 已执行：本地独立文件夹测试（无真实 SMB 数据），新增、扩展名过滤、增量更新、覆盖关闭、同时间戳本地编辑、未知文件保护、源删除、桌面恢复、递归结构、取消、目录重叠、目标符号链接、损坏状态、切换源。
- 已执行：使用 Microsoft .NET Framework 4.7.2 引用程序集交叉编译 WinForms 单文件 EXE；PE GUI 格式及产物大小检查。
- 待 Windows 真机验证：托盘交互、不同 DPI、重定向桌面、当前域身份及指定账号真实 SMB（Credential Manager 重启后读取）、断网恢复、文件锁、登录自启。没有把密码或公司文件上传到 GitHub。开发机为 macOS，不宣称已在真实 Win10/11 上运行。
- 程序未使用商业代码签名证书，Windows SmartScreen/企业安全策略可能提示未知发布者；请按组织规定验证 SHA256 后使用，不关闭安全防护。
