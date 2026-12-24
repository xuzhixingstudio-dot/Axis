# Reference 遥测与热控 Daemon

## 免安装联调

在仓库根目录用普通权限运行 `dotnet build`，以下两个终端都切到同一工作树根目录。不要从管理员终端启动 UI。请先确认构建来源和内容可信。

管理员 PowerShell 单次探测并保存脱敏 JSON，然后按需启动前台服务。单次探测只写标准输出，可省略管道及后续的保存命令。前台服务在 Ctrl+C、锁屏或本地会话切换时退出。

```powershell
$d = '.\src\UniHub.Daemon\bin\Debug\net10.0-windows\UniHub.Daemon.exe'
New-Item -ItemType Directory -Force .\temp | Out-Null
& $d --probe-sensors | Tee-Object -FilePath .\temp\pawnio-live-probe.json
& $d --console
```

同一 Windows 用户的普通 PowerShell 运行以下命令。开发模式仅信任同用户、同会话、已提权且路径与构建布局匹配的 Daemon。控制台使用 UAC 配对令牌的登录 SID，只开放 UI 管道。

```powershell
& .\src\UniHub.Host\bin\Debug\net10.0-windows10.0.26100.0\win-x64\UniHub.Host.exe --mode=daemon-dev
```

## 数据边界

- 每秒发布只读快照，NVML、主板、鼠标和耳机各自限频。默认 Host 仅在用户手动调节时发起热控请求。`--mode=daemon-dev` 只查看遥测。Daemon 仅受理白名单内的热控命令，其他操作返回 `Locked`。本模式不采集交互桌面的音频和显示配置。
- 只有管理员或 LocalSystem 且 PawnIO 正在运行时，才通过 LHM 的 `AmdFamily17.ReadSmn/ReadMsr` 读取 9950X3D 温度和封装能耗差分。未提权、驱动未运行、模块无读数分别报告 `ElevationRequired`、`PawnIoNotRunning`、`PawnIoReadUnavailable`。进程不会安装、启动或切换驱动。
- NVMe 的健康状态、温度和剩余寿命来自 Windows CIM。匹配 MS-7E48 时通过签名 PawnIO 读取 NCT6687-R，优先合并直读电压、温度和转速，保留已有的 WMI 发布数据。没有发布源就保留缺失，探测 JSON 的 `MissingChannels` 列出缺少的 Reference 传感器，不输出原始实例路径、序列号或硬盘名称。模块没有读数时退出码为 1，部分通道缺失时请检查 `Status`。
- 固定 [LibreHardwareMonitorLib 0.9.6](https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.6)，源码提交 `3d331e3370efb858411f19511373eff65a218701`。通过 PackageDownload 仅引用 win-x64/net10.0 DLL，MSBuild 固定 SHA-256。该 DLL 的 12 个资源均为 PawnIO 模块。常规包引用会额外带入 RAMSPDToolkit-NDD 1.4.2 等依赖，预发布版 0.9.7-pre804 还依赖含 HAWK.sys.gz 的 BlackSharp.Driver 1.0.0，均未部署。
- 禁止调用整机 `Computer.Open()`。稳定版 [Nct677X 初始化](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Motherboard/Lpc/Nct677X.cs#L553-L565) 会写配置，[SuperIOHardware.Close](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/3d331e3370efb858411f19511373eff65a218701/LibreHardwareMonitorLib/Hardware/Motherboard/SuperIOHardware.cs#L6149-L6150) 会调用 SetControl，且 SMBIOS 解析含主板序列号。清空历史设置不能消除这些行为。预发布版也有同类写入。

## 手动热控

从同一便携目录以管理员身份启动 `UniHub.Daemon.exe --console`，再以普通用户身份启动 `UniHub.Host.exe`。工作台只向验证过的 Daemon 发送请求。启动不接管，传感器超时 3 秒、正常退出和休眠时归还自动控制，客户端心跳丢失 5 秒也会归还。强杀 Daemon、断电或硬件通信故障时无法保证恢复。

功耗墙为 400–600 W，GPU 各风扇可设 30–100% 或独立使用 3–4 点曲线。主板 CPU 与 SYS1–7 风扇最低 30%，温源可选 CPU Tctl、GPU、VRM MOS 或 PCH，水泵最低 40% 且每次需确认。自动按钮只归还本会话接管的通道。出现回读告警后先恢复自动，再核对实测值。

## 服务部署

首次部署运行管理员命令 `scripts/install-daemon.ps1 -SourceDir <已核验的便携包目录>` 后执行 `Start-Service UniHubDaemon`。脚本拒绝覆盖现有目录。手工部署时，管理员将审核过的 x64 发布文件放在 `%ProgramFiles%\UniHub`，确保目录、所有子目录及文件只允许管理员、SYSTEM 或 TrustedInstaller 修改且由这些主体所有。管理员运行 `scripts/install-daemon.ps1` 注册服务，再用 `Start-Service UniHubDaemon` 启动。普通用户从该目录运行 `UniHub.Host.exe --mode=daemon`，此模式只接受 Session 0、LocalSystem 所有的管道。卸载用 `scripts/uninstall-daemon.ps1`，保留部署文件。

服务名为 `UniHubDaemon`，以 LocalSystem 在 Session 0 运行。服务只为当前已解锁的本机控制台会话建立管道。部署时将 `UniHub.Host.exe`、`UniHub.SessionAgent.exe` 和服务放在同一个管理员保护目录，使用各自的原生 apphost 启动。代理在用户桌面以普通权限运行。客户端按角色使用 `NamedPipeHubClient` 或 `NamedPipeAgentClient`。服务按客户端进程路径、会话及管道 ACL 校验身份，两个客户端均需通过非提权检查。

当前代理通道只记录前台状态，没有接入实体 macroDeck 按键源。代理仅在轮询应答中接受已登记的手动动作 ID，当前为 `macroDeck.calculator` 与 `macroDeck.notepad`。全屏分类结合窗口边界、样式和 Shell 的 Direct3D 全屏状态，供自动隐藏和场景判断参考。

## 可信插件

服务在启动时读取安装目录下的 `trusted-plugins.json`。缺少该文件时注册表为空。清单由宿主发行方独立提供，内容为数组，每项包含插件目录名 `id` 和路径到 SHA-256 十六进制摘要的字典 `sha256`。摘要按原始文件字节计算。插件包位于 `Plugins/<id>/`。清单须覆盖包内全部文件，包括 `manifest.json` 自身。包内路径用斜杠分隔，禁止绝对路径、父目录引用和重解析点。

例如，下列包需要宿主清单登记三个文件，即 `manifest.json`、`Sample.dll` 和 `schema.json`。包内的 `manifest.json` 采用以下格式。

```json
{
  "assembly": "Sample.dll",
  "entryType": "Sample.Source",
  "managed": [],
  "native": [],
  "configuration": [],
  "schema": ["schema.json"]
}
```

全部包通过核验后，宿主可调用 `registry.Plugins[id].Create<T>()` 实例化入口。服务骨架默认不激活插件。托管加载使用已核验字节，原生库按登记路径再次比对，系统依赖搜索限定在 System32。插件在服务进程内执行，只应登记与宿主同等可信的代码。更新需重启服务。

## 验证

在非提权 Windows 交互会话中从仓库根目录运行以下命令。

```powershell
dotnet build
dotnet test --no-build
```
