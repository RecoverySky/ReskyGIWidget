# ReskyGIWidget 打包与安装

本目录提供两种分发方式，应用代码会自动识别运行模式：

| 模式 | 数据目录 | 开机自启 | 说明 |
|---|---|---|---|
| MSIX 安装版 | `%LOCALAPPDATA%\Packages\<包族名>\LocalState` | `startupTask` 扩展（系统启动项设置中可见） | 首次启动会从绿色版目录迁移设置/Cookie/设备指纹/头像缓存 |
| 绿色版（解压即用） | `%LOCALAPPDATA%\ReskyGIWidget` | 当前用户注册表 Run 项 | 不改系统，不注册包 |

单实例互斥量两个版本共用（`Local\ReskyGIWidget.SingleInstance`），同时只会运行一个进程。

## 构建 MSIX

需要 Windows 10/11 SDK（含 `makeappx.exe` 与 `signtool.exe`）。

```powershell
powershell -ExecutionPolicy Bypass -File .\packaging\build-msix.ps1
```

默认产物：

- `dist\msix\ReskyGIWidget_1.0.3.0_x64.msix`
- `dist\msix\ReskyGIWidget.cer`（自签名证书公钥）

可用参数：

- `-Version 1.0.3.0` 指定四段版本号（默认取 csproj 的 `Version` 补 `.0`）
- `-Publisher "CN=你的发布者"` 修改清单发布者（必须与签名证书 Subject 一致）
- `-PfxPath certificate.pfx -PfxPassword 密码` 用正式代码签名证书签名
- `-FrameworkDependent` 不内嵌 .NET 运行时（需要目标机器安装 .NET 8 Desktop Runtime）
- `-TrustCert` 将自签名证书导入当前用户 `TrustedPeople`
- `-Install` 构建后直接安装
- `-NoSign` 只打包不签名（一般仅用于调试，安装会被拒绝）

默认发布为 `win-x64` 自包含版本，目标机器无需安装 .NET。

## 安装 / 更新 / 卸载 MSIX

```powershell
powershell -ExecutionPolicy Bypass -File .\packaging\install-msix.ps1 -MsixPath .\dist\msix\ReskyGIWidget_1.0.3.0_x64.msix -Run
```

脚本会自动把同目录下的 `ReskyGIWidget.cer` 导入 `LocalMachine\TrustedPeople`：管理员运行直接导入；普通用户运行会弹出 UAC 请求提权导入（Windows 校验 MSIX 签名要求证书在机器级受信任存储中，当前用户存储不够）。随后执行 `Add-AppxPackage`。`-Run` 会在安装完成后从“开始”菜单的应用入口启动。

自签名证书的安装需要管理员权限点一次 UAC，这是 Windows 对自签名 MSIX 的限制，与脚本无关。

卸载：

```powershell
Get-AppxPackage -Name ReskyGIWidget | Remove-AppxPackage
```

注意：

- 使用自签名证书时，只有信任了 `.cer` 的电脑才能安装；对外分发建议使用受信任的代码签名证书（`-PfxPath`）。
- 卸载 MSIX 会一并删除包的 `LocalState` 数据（Cookie、设置、设备指纹等）。
- 已登录绿色版后安装 MSIX 版，首次启动会自动复制绿色版的 `settings.json`、`device.json` 与 `avatars` 缓存；反过来不会自动迁移。

## 构建绿色版

```powershell
powershell -ExecutionPolicy Bypass -File .\packaging\build-portable.ps1
```

默认产物：

- `dist\portable\ReskyGIWidget\`（可直接运行的目录，含 `ReskyGIWidget.exe`）
- `dist\portable\ReskyGIWidget-portable-win-x64-<Version>.zip`

同样支持 `-FrameworkDependent`（默认自包含）与 `-NoZip`。

绿色版解压即用，数据保存在 `%LOCALAPPDATA%\ReskyGIWidget`，开机自启写入当前用户注册表 Run 项。

## GitHub Actions 自动打包与发布

仓库内置 `.github/workflows/release.yml`：

- 推送 `v*` 标签（如 `v1.0.3`）时自动构建 MSIX 与绿色版，并创建/更新同标签的 GitHub Release，上传 `.msix`、`.cer`、绿色版 `.zip` 与 `SHA256SUMS.txt`；同时把产物上传为 workflow artifact。
- 也可以在 Actions 页面手动运行 `Build and Release` 工作流，可指定版本号（留空则读取 csproj 的 `Version`）、是否预发布、是否创建 Release。
- 发布默认使用自签名证书，证书公钥 `ReskyGIWidget.cer` 一并作为 Release 附件；用户下载后运行 `install-msix.ps1` 信任证书即可安装。如需正式签名证书，可在工作流中扩展 secrets 传入 `-PfxPath`。
