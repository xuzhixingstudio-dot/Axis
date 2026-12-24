# Code signing policy · 执一 (Axis) 代码签名政策草案

**现状为未签名，尚未申请或获得 SignPath Foundation 批准。** 本页描述拟采用的发布规则。现有安装器的校验和、内部文件清单和上游组件签名均不能证明 Axis 已获 Authenticode 签名。

## 项目成员与审签责任

成员以[项目主页](../README.md)所链接的公开仓库权限组为准。启用前在本页公开各组成员的账号或可公开访问的成员列表，不能公开核验时暂停签名。当前没有获授权的签名批准人。

- Authors（作者）为具有直接写入权限的维护者，对源码和构建定义负责。
- Reviewers（复核人）为获指定的维护者，逐项复核外部贡献及工作流、依赖和权限变化，记录审核意见。
- Approvers（审签人）由项目团队明确授权，逐次检查标签、提交、审核记录、CI 身份、产物摘要和许可证据，手动批准每个请求。权限变更及时撤销旧授权。关键账号启用多因素认证。

只签来自公开仓库受保护提交、由受控 CI 在干净环境构建的发布产物。固定依赖与构建工具，隔离外部拉取请求，禁止任意上传、本地替换或让未受信任代码使用签名凭据。先签自有可执行文件，再生成载荷校验清单和安装器，最后签安装器、加可信时间戳并重算 SHA-256。将提交、构建记录、批准记录与最终摘要对应留档。发现异常立即停止签发，通知证书提供方，撤下受影响版本并公开说明。

不静默捆绑或安装第三方内核驱动。PawnIO 仅由用户按需交互安装[官方签名包](https://pawnio.eu/)，安装前核对发布者。单独分发的模块及其许可见[第三方清单](../THIRD_PARTY_NOTICES.md)。不代签驱动，不承诺绕过反作弊、SmartScreen 或系统安全策略。

## 隐私与公开披露

硬件报告在本地预览，由用户决定是否复制并提交。打开外部链接、向 GitHub 提交或请求下载时，目标站点可收到网络请求信息，适用 [GitHub 隐私政策](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement) 或相应供应商政策。启用前逐项复核应用、安装器、依赖及第三方服务的联网行为，补齐隐私政策链接。如有向非用户指定系统传输用户数据的功能，须在安装时展示政策并提供禁用选项，未满足则不签发。

按 [SignPath 条款](https://signpath.org/terms) 在主页、下载页和发布页以 **Code signing policy** 为标题或链接指向本页。仅在获批且实际采用后添加署名 “Free code signing provided by [SignPath.io](https://signpath.io/), certificate by [SignPath Foundation](https://signpath.org/)”。申请前先取得 Windows App SDK 和 Win2D 二进制能否适用专有组件限制下 System Libraries 例外的书面确认，另行核实再分发权。

## 选择与验证

| 方案 | 费用与限制 |
| --- | --- |
| SignPath 免费开源签名 | 符合资格并获批后免费，受项目、依赖、构建来源和审签要求约束。 |
| 个人或组织 OV 代码签名证书 | 预算约 $150–$300/年，仅作估算。个人资格、证书类型、硬件令牌或托管费以签发机构报价为准。仍需积累 SmartScreen 信誉，新文件可能提示。 |
| 维持未签名 | 无证书费。SmartScreen 可能警告，强制模式下 Smart App Control 可能直接拦截未知未签名程序。 |

下载后在 PowerShell 中将 `$file` 设置为待核文件，运行 `Get-FileHash -Algorithm SHA256 -LiteralPath $file`，与公开发布记录逐字核对。再运行 `Get-AuthenticodeSignature -LiteralPath $file | Format-List Status,SignerCertificate,TimeStamperCertificate`。未签名通常显示 `NotSigned`。对宣称已签名的版本要求 `Valid`，另核对发布者、时间戳与证书链。摘要不符、签名异常或被拦截时停止运行并核查来源，不关闭保护。有效签名也不能保证软件无漏洞或一定获准运行。

参阅微软的 [SmartScreen 信誉说明](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation) 和 [Smart App Control 说明](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/overview)。
