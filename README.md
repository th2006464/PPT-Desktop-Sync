# PPT-Desktop-Sync

Windows 系统托盘小工具：定时扫描指定 SMB 共享目录，将 PowerPoint 文件**单向复制/更新**到当前登录用户的桌面。支持配置 SMB 路径、用户名、密码并安全保存。

> v0.1.0：下载 [Releases](https://github.com/th2006464/PPT-Desktop-Sync/releases/latest) 中的单文件 EXE，放在固定目录后双击运行。首次打开设置，保存后在通知区域后台同步。无需 Office 或额外安装 .NET 8。实机验收范围见 [开发与测试](docs/DEVELOPMENT.md)。

## 1. 目标与范围

- Windows 用户登录后可自动运行，无主窗口，右下角通知区域常驻图标（Windows 可能将其折叠到“^”隐藏图标）。
- SMB 源路径由用户设置，支持 UNC 路径，如 `\\\\server\\share\\Presentations`。可使用当前 Windows 登录身份，或使用单独的 SMB 用户名和密码。
- 用户可保存设置、测试连接，密码不能明文保存到 JSON、注册表、日志、Git 仓库或程序目录。
- 每隔设定时间扫描一次；支持 `.ppt`、`.pptx`、`.pps`、`.ppsx`，忽略 Office 临时文件 `~$`。
- 新增或更新的文件自动同步到**当前登录用户真实桌面路径**（包括桌面重定向/OneDrive）。不修改、不删除 SMB 上的源文件。
- 支持单击/双击图标打开设置，右键菜单“开始同步 / 暂停同步 / 立即同步 / 设置 / 查看日志 / 退出”。
- 无须运行 Windows 服务；以当前用户会话运行，普通场景不要求管理员权限。
- 支持 Windows 10 1809 及更新版本、Windows 11（内置 .NET Framework 4.7.2 或更新 4.x）。不打包运行时，单 EXE 目标小于 5 MB；不支持 Windows 7。

## 2. 交互和状态

### 2.1 托盘右键菜单

```text
PPT-Desktop-Sync
状态：正在监控 / 正在复制 / 已暂停 / SMB 连接失败
──────────────────
开始同步          （已运行时禁用）
暂停同步          （已暂停时禁用）
立即同步
──────────────────
设置...
查看日志
──────────────────
退出
```

- 启动时载入配置并尝试扫描；没有配置时进入“需要配置”状态，弹出设置窗口（仅首次或配置无效时）。
- 点击“暂停同步”：停止启动新扫描任务，当前正在复制的文件安全完成或取消并清理临时文件，然后标记为暂停；不退出程序。
- 点击“开始同步”：恢复定时任务并立刻检查一次。
- 点击“立即同步”：运行一次扫描；已在扫描时不重复启动。暂停状态下允许一次性手动扫描，之后仍维持暂停。
- 点击“退出”：安全取消任务、释放 SMB 连接、退出进程并移除托盘图标。
- 单实例 Mutex：同一登录会话同一用户仅运行一个实例；再次运行时显示已有实例的设置窗口。
- 图标状态：绿色=监控中，蓝色=复制中，灰色=暂停，红色=错误，黄色=未配置/需要凭据。鼠标悬停显示简短状态和最近同步时间。
- 同步成功默认不弹通知；首次错误/状态变化可以显示一次气泡通知，错误持续时避免通知轰炸。

### 2.2 设置界面（WinForms）

```text
┌─ PPT-Desktop-Sync 设置 ─────────────────────────────┐
│ SMB 共享路径 [\\server\share\PPT              ] │
│ 认证方式  (●) 使用当前 Windows 身份  ( ) 指定账号  │
│ 用户名      [DOMAIN\username                    ] │
│ 密码        [••••••••••••                       ] 👁│
│              [测试连接]                          │
│                                                      │
│ 目标目录    当前用户桌面 [浏览...]                  │
│ 扫描间隔    [60] 秒                                  │
│ [ ] 包含子文件夹                                    │
│ [✓] 源文件更新时覆盖本地文件                        │
│ [✓] 登录后自动启动                                  │
│ [✓] 保存 SMB 登录凭据（安全保存）                  │
│                                                      │
│ [保存并开始] [取消]                                  │
└──────────────────────────────────────────────────────┘
```

- 路径、用户名可持久化保存；密码输入框默认遮蔽，允许更新或清除密码，不在重新打开时回填可读的真实密码。
- 未勾选“保存凭据”时，仅在当前进程内持有密码；进程退出后必须重新输入。
- 用户名支持 `DOMAIN\username`、`username@domain`、本地 SMB 服务器账户 `SERVER\username`；根据 Windows SMB API 的实际能力验证。
- “测试连接”只测试身份验证、目录可列举性和读权限，不在共享目录中创建/修改文件。
- 不要求用户输入桌面路径；默认使用 `Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)` 或 Windows Known Folder API；目标目录支持用户修改，但必须显示最终解析的路径。
- 目标目录不允许设置在源目录内部，防止自我循环。
- 保存配置应进行路径校验与原子写入，并提示连接失败原因，不回显密码。

## 3. 技术选型

- C# + .NET Framework 4.7.2 + Windows Forms（WinForms），使用 Windows 自带框架。
- `NotifyIcon` + `ContextMenuStrip` 常驻通知区；`ApplicationContext` 管理无主窗口生命周期。
- 后台扫描使用 WinForms Timer 调度 `Task` + `CancellationToken`，扫描互斥，避免重复运行和卡顿 UI。
- Windows SMB 使用原生 UNC 路径；当前身份直接读取，指定账号通过 `LogonUser(LOGON32_LOGON_NEW_CREDENTIALS)` 和 `WindowsIdentity.RunImpersonated` 建立独立的出站认证上下文，不映射盘符或断开其他应用的连接。
- 配置使用 `%LOCALAPPDATA%\PPT-Desktop-Sync\config.json`；日志和同步状态也放在该用户目录。
- 凭据首选 **Windows Credential Manager（凭据管理器）** 中的 Generic Credential，由当前用户上下文存取；保存目标名为 `PPT-Desktop-Sync:<路径及账号的哈希>`。不使用可逆明文 JSON；若选 DPAPI（CurrentUser）作为替代，也必须限制文件 ACL，禁止跨用户解密。
- 发布单文件 AnyCPU WinForms EXE（Windows x64 原生运行），只依赖系统自带的 .NET Framework，不需要安装 Office。
- 用户登录自启：优先当前用户 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 或用户计划任务，不能用 SYSTEM 启动后再猜测桌面。

## 4. 本地设置格式（示例）

```json
{
  "schemaVersion": 1,
  "sourcePath": "\\\\fileserver\\share\\PPT",
  "authMode": "explicit",
  "username": "DOMAIN\\employee",
  "saveCredential": true,
  "targetMode": "desktop",
  "targetPath": "",
  "scanIntervalSeconds": 60,
  "includeSubfolders": false,
  "overwriteUpdatedFiles": true,
  "autoStartOnLogin": true
}
```

**重要：** 凭据管理器条目名称根据共享路径及用户名计算，不写入密码本身；任何示例、测试文件、Issue、日志均不能包含真实凭据。项目 `.gitignore` 排除本地配置、日志、缓存和构建结果。

## 5. SMB 身份验证与安全规则

1. 使用当前 Windows 身份时，不保存额外账号密码。
2. 选择指定账号时，调用 Windows 凭据管理器进行保存/读取；凭据以当前用户权限访问。
3. 访问共享目录采用最小权限账号（只读即可），不请求管理员权限。
4. Windows 同一用户会话连接同一个 SMB 服务器时，可能不允许同时使用两套不同凭据（典型错误 1219）。应提示用户处理既有连接，**不得擅自执行 `net use * /delete`** 或断开其他应用会话。
5. 断网、访问拒绝、凭据错误、路径不存在、磁盘空间不足时，显示具体错误、记录脱敏日志并指数退避重试；不对密码进行无限高频尝试。
6. 密码绝不写入日志、命令行参数、异常字符串或崩溃诊断包。
7. 不跟随源目录外部的可疑符号链接/重解析点；处理异常文件名、大小写冲突、超长路径，避免目标路径逃逸。
8. “删除保存的凭据”应仅删除本程序对应的凭据条目。

## 6. 同步规则

1. 默认每 60 秒轮询一次。可以配置 30 秒、60 秒、300 秒等；设置合理的最小间隔（建议不低于 10 秒）。
2. 枚举指定文件夹文件，可选择递归扫描子文件夹；只处理扩展名 `.ppt` / `.pptx` / `.pps` / `.ppsx`（大小写不敏感），忽略 `~$` 开头的 Office 临时文件。
3. 新文件 -> 复制；已存在且源文件大小及最后修改时间未变化 -> 跳过；存在变化 -> 在覆盖选项允许时更新。
4. 同步状态记录源文件相对路径、大小、UTC mtime、目标文件名及上次成功结果；必要时使用 SHA-256 消除时间戳不可靠导致的误判。不要每轮都无条件计算远程大文件哈希。
5. 源文件可能仍在上传：比较两次采样文件长度与修改时间，确认稳定，或等待短暂稳定窗口再复制。复制前后重新校验，发现源文件变化则重试。
6. 先复制到目标目录同卷临时文件，写入完成后再原子替换/重命名，避免半成品 PPT。遇到文件被 PowerPoint 打开锁定，跳过并在下一轮重试，不影响其他文件。
7. 删除源文件**不会删除**桌面对应文件。桌面文件被用户删除后，下一轮可恢复同步。
8. 用户手动编辑了桌面 PPT 时，不应无提示覆盖本地修改：优先检测本地相对上次同步状态的变化，按配置“跳过并记录冲突/覆盖（需显式开启）”处理；默认保留用户修改。
9. 多个子目录下同名文件：递归模式默认保留相对目录结构于目标子目录，或使用稳定、可预期的重命名策略，防止互相覆盖。
10. 网络恢复后自动继续；操作需幂等，单个损坏或不可读文件不阻塞全部同步。

## 7. 建议模块和项目结构

```text
PPT-Desktop-Sync/
├── README.md
├── docs/
│   └── DEVELOPMENT.md
├── src/
│   └── PPTDesktopSync/
│       ├── Program.cs
│       ├── TrayApplicationContext.cs
│       ├── SettingsForm.cs
│       ├── Models/AppConfig.cs
│       ├── Services/SyncService.cs
│       ├── Services/SmbConnectionService.cs
│       ├── Services/CredentialService.cs
│       ├── Services/ConfigService.cs
│       ├── Services/StartupService.cs
│       └── Services/LoggingService.cs
├── tests/
│   └── PPTDesktopSync.Tests/
├── scripts/
│   ├── build.ps1
│   └── publish.ps1
└── .gitignore
```

## 8. 测试和验收标准

- [ ] 运行 EXE 后出现右下角托盘图标（如被 Windows 隐藏，可在“^”中找到），主界面不常驻。
- [ ] 右键菜单可开始、暂停、立即同步、打开设置、查看日志、退出。
- [ ] 可保存 SMB 路径和用户名；勾选保存凭据后重启程序无需重新输入密码，且配置文件中没有明文密码。
- [ ] “测试连接”可分别验证当前 Windows 身份和独立 SMB 身份。
- [ ] 当前用户桌面（含 OneDrive 重定向）定位正确。
- [ ] 新增 PPT 自动复制；未改变不重复写入；源文件更新后按策略更新；源文件删除不清理桌面。
- [ ] 当本地文件已有用户修改时默认不覆盖，并记录冲突。
- [ ] 文件正在写入、被占用、网络断开、认证失败时无崩溃，不产生损坏的最终文件。
- [ ] 手动暂停、恢复、退出时没有重复扫描或残留临时文件。
- [ ] 同用户重复启动不会创建两个同步实例。
- [ ] 密码不出现在配置文件、日志、异常弹窗或 Git 提交中。
- [ ] 可在 Windows 10 1809+ / Win11 上使用单文件 EXE，无须额外安装 .NET Framework 或 Office。

## 9. MVP 开发顺序

1. WinForms 托盘、右键菜单、单实例与设置窗口。
2. 配置文件保存、Credential Manager 凭据管理及测试 SMB 连接。
3. 文件过滤、定时增量同步、临时文件安全替换与冲突保护。
4. 日志、网络异常重试、用户登录自动启动。
5. 单文件打包、单元测试与真实 SMB 环境验证。

## 10. 后续可扩展

- 多个 SMB 目录及独立同步规则。
- “文件同步历史”窗口，查看最近复制的 PPT。
- 同步完成通知开关、部署策略模板（AD GPO）。
- 文件大小上限、白名单和带宽限制。

## License

待项目所有者决定。
