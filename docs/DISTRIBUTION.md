# 执一 (Axis) 分发前核查

当前只准备清单，未提交 winget，也未上架 Microsoft Store。以下每项需要留存对应版本的证据。许可、签名披露或安装回归未核清时不发布二进制。

## 二进制与对应源码

- [ ] 对安装器、便携包、解包文件分别记录版本、来源、SHA-256、许可证、通知、可分发文件列表及对应源码。与[第三方清单](../THIRD_PARTY_NOTICES.md)和实际载荷逐文件比对，排除厂商图片、未授权工具与驱动安装包。
- [ ] Axis 使用 [GPL-3.0-or-later](../LICENSE)。按 [GPL 第 1、6、10 节](https://www.gnu.org/licenses/gpl-3.0.html)复核链接组件兼容性、系统库例外、完整对应源码、构建和安装脚本、适用时的安装信息及不得附加限制。下载页同时提供匹配版本源码和许可，保存可重建证据。另核对 MIT 协议包及 LGPL 的 PawnIO 模块源码、替换和通知义务。
- [ ] **Win2D 1.4.0**。核对 [Microsoft.Graphics.Win2D](https://www.nuget.org/packages/Microsoft.Graphics.Win2D/1.4.0) 的 x64 原生库 `Microsoft.Graphics.Canvas.dll` 和 `Microsoft.Graphics.Canvas.Interop.dll` 的哈希。源码 MIT 不足以确认微软预编译文件授权。包内许可链接未提供可核实的适用文本，须取得并存档适用条款，确认两库、打包方式及 GPL 兼容性后再放行。
- [ ] **Windows App SDK**。按实际锁定版本逐包核对 [WinUI](https://www.nuget.org/packages/Microsoft.WindowsAppSDK.WinUI/2.7.2)、Base、Foundation、InteractiveExperiences 的 `license.txt`、通知与可再分发清单，分别检查自包含和框架依赖部署。复核 .NET、VC 运行库及传递依赖，留存适用 EULA 和书面答复。签名服务接受组件不等于取得分发许可。
- [ ] 按[代码签名政策](SIGNING_POLICY.md)披露真实状态。签名后重新核验最终文件摘要。PawnIO 驱动仅由用户按需交互安装官方签名包。

## winget 提交顺序

1. 先完成上述审查及隔离环境安装测试。发布公开、正式、非草稿且非预发布的 GitHub Release。使用[项目主页](../README.md)链接的公开仓库，匿名复下载固定标签下的 x64 安装器。禁止使用 latest、临时令牌或覆盖旧资产。核对最终 SHA-256、发布者和版本，完成杀软扫描并复核结果。
2. 从仓库根目录使用 PowerShell 7。下面的变量依次为安装器三段数字版本、该 Release 的稳定 HTTPS 下载地址、本地复下载文件和新的空输出目录。仅允许公开仓库的单段标签和 ASCII 安装器文件名。默认架构版本为 1.9.0，兼容检查可指定 `-ManifestVersion 1.6.0`。

   ```powershell
   $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
   ./scripts/generate-winget-manifests.ps1 -Check
   ./scripts/generate-winget-manifests.ps1 -Version $version -InstallerUrl $url -InstallerSha256 $hash -OutputDir $out -Strict
   ./scripts/generate-winget-manifests.ps1 -Check -Strict -OutputDir $out -Version $version -InstallerUrl $url -InstallerSha256 $hash
   winget validate --manifest $out
   ```

   默认 `-Check` 只检查[四份模板](../packaging/winget/)，允许完整占位符组。正式检查必须指定输出目录并使用 `-Strict`，传入独立核实的三项值可检测格式合法的替换。离线脚本不验证远端文件或扫描病毒。
3. 在干净 Windows 11 x64 环境通过 `winget validate` 后，用 `winget install --manifest $out --silent` 试装，再对已装旧版本运行 `winget upgrade --manifest $out --silent`。检查管理员授权、应用列表中的版本与卸载登记。按 [Inno 安装定义](../installer/UniHub.iss)使用 machine 范围，静默参数为 `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`。原地升级，不先卸载，不传任务覆盖参数。首次安装不自动启用 UniHubDaemon。升级分别验证未安装、运行、已停止三种状态，保留原有服务及运行状态。移除项有 `dontinheritcheck` 并受交互检查保护。
4. 从版本清单读出包标识符，用 `winget uninstall --id $id --exact --silent` 验证卸载登记与退出码。清单无独立卸载开关字段，另在独立安装快照对登记的 [Inno 卸载程序](https://jrsoftware.org/ishelp/topic_uninstcmdline.htm)测试 `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`。核实服务和启动项清理、个人设置保留、无强制重启。记录日志并检查失败恢复。
5. 核对[多文件规范](https://learn.microsoft.com/en-us/windows/package-manager/package/manifest)与[社区仓库流程](https://learn.microsoft.com/en-us/windows/package-manager/package/repository)。获得单独发布授权后，按标识符首字母、发布者、包名、版本分层放入社区仓库，提交四份文件并等待自动扫描与人工审核。通过前不宣称已收录。

## Microsoft Store 精简版可行性

商店分发的 MSIX 由 Microsoft 重签。MSIX 技术支持部分服务，但 [packagedServices 等受限能力](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/app-capability-declarations)涉及额外审批，不能假定商店允许现有提权流程。本精简版按无此权限设计，无法携带 LocalSystem 服务、内核驱动和依赖它们的主板 Super I/O 传感与风扇控制。仅考虑体验模式、用户态界面及通过沙箱与设备权限实测的功能。须另测包身份、托盘、自启动、升级卸载及数据迁移。GPL 与商店条款、重签、安装限制及源码提供方式的兼容性待核实，完成前不上架。
