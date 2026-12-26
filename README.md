# PCL Miao

> **第三方二次创作声明**：本项目是第三方基于 [Plain Craft Launcher (PCL)](https://github.com/Meloong-Git/PCL) 的源代码独立进行的二次创作，**不是 PCL 官方版本**，与原作者龙腾猫跃、Meloong-Git 组织及成都瓜皮龙科技有限公司无隶属关系，也不代表其立场。

PCL Miao 是一个 Minecraft Java 版启动器，保留上游的界面与功能，并接入了自建的更新与公告服务器。

## 相对上游的主要改动

- **自带更新源**：更新与公告不再依赖上游服务器。客户端向自建面板（`panel/`）读取 `config.json`，实现公告推送、版本检查与自更新替换（见 `Modules/ModServer.vb`）。
- **反馈渠道改为 QQ 群**：原先指向上游 GitHub 仓库的反馈、投票、讨论入口统一改为加入交流群（群号见「反馈」）。
- **重命名为 PCL Miao**：窗口标题、关于页、程序集信息一并调整。
- **关闭匿名上报**：`ClsBaseUrl` 为空，启动器不上报任何数据；关于页与设置页的文案已据实修改。
- **包含发布后台**：`panel/` 是一套零依赖的 Python 发布面板，用于管理公告、上传安装包、生成 `config.json`。

## 构建

需要 Visual Studio（含 WPF/.NET Framework 4.8 工具链）与 .NET SDK。

```powershell
# 平台参数必须写成 "Any CPU"（写 AnyCPU 会报 MSB4126）
& "C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe" `
  "Plain Craft Launcher 2.sln" /t:Build /p:Configuration=Release '/p:Platform=Any CPU'
```

产物在 `Plain Craft Launcher 2\bin\Plain Craft Launcher 2.exe`。

### 密钥注入

仓库内**不含任何真实密钥**。`Modules/ModSecret.vb` 中两个密钥的默认值为空，通过环境变量读取：

| 环境变量 | 用途 |
| --- | --- |
| `PCL_MS_CLIENT_ID` | 微软登录 OAuth ClientId |
| `PCL_CURSEFORGE_API_KEY` | CurseForge API Key |

本地构建时先设好环境变量再编译：

```powershell
$env:PCL_MS_CLIENT_ID = '你的 ClientId'
$env:PCL_CURSEFORGE_API_KEY = '你的 CurseForge Key'
```

未设置时启动器仍可运行，但微软登录与 CurseForge 资源下载会失败。GitHub Actions 通过仓库 Secrets 的 `CLIENT_ID` 与 `CURSEFORGE_API_KEY` 注入（见 `.github/workflows/build.yml`）。

## 发布后台

`panel/` 内是自建更新面板，部署与发版说明见 [panel/README.md](panel/README.md)。

## 反馈

- QQ 群：**1141694896**
- 提 Bug 时请附上 `PCL` 文件夹下带错误信息的 `Log(1~5).txt`。

## 许可与版权

- 本项目的许可与使用规则见 [LICENCE](LICENCE)，该文件同时是上游《PCL 分发有限许可》与《PCL 存储库合理使用指南》的延续，请一并遵守。
- 上游 PCL 版权归龙腾猫跃及贡献者所有；本二次创作部分的修改由本仓库作者维护。
- `MeloongCore/`、`PCLCS/` 以及各处第三方组件的授权信息见程序「关于」页的许可列表。
- 非 MINECRAFT 官方产品。未经 MOJANG 或 MICROSOFT 批准，也不与 MOJANG 或 MICROSOFT 关联。
