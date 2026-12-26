# liquid-glass-kit

可搬移的 Liquid Glass UI 技能包：把这个玻璃组件库装进任意 React 19 + Tailwind v4 项目，并附一个 Deploy 按钮模板。

## 包里有什么

| 路径 | 作用 |
| --- | --- |
| `SKILL.md` | 技能说明（DSH 格式）：AI 读到它就知道怎么装、怎么用、哪里有坑 |
| `install.ps1` | 一键安装：组件 + `@ui-sdk` 依赖 + tsconfig target + eslint ignore |
| `use-in.ps1` | 把技能铺进某个工作区，让那个工作区的会话也能用 |
| `vendor/liquid-glass/` | 38 个组件源码的离线副本（与 CLI 安装结果逐字节一致） |
| `templates/deploy-button.tsx` | Deploy 按钮（Deploy → Deploying… → Deployed ✓） |

## 用在某个项目里

```powershell
# 在线安装（走 shadcn CLI，需要网络）
powershell -ExecutionPolicy Bypass -File .\install.ps1 -ProjectDir C:\code\my-app

# 离线安装（从 vendor 复制，无网络）
powershell -ExecutionPolicy Bypass -File .\install.ps1 -ProjectDir C:\code\my-app -Offline

# 已装过要覆盖 / 依赖自己管
powershell -ExecutionPolicy Bypass -File .\install.ps1 -ProjectDir C:\code\my-app -Offline -Force -NoDeps
```

装完在页面里：

```tsx
import { GlassActionButton } from '@/components/liquid-glass'
```

## 让别的会话 / 别的工作区也能用

DSH 的技能按工作区装配，路径是 `<工作区>/.dsh/skills/<名字>/SKILL.md`。把本包铺进目标工作区：

```powershell
.\use-in.ps1 -Workspace C:\code\my-workspace
```

它会：复制 `SKILL.md` 到 `<工作区>/.dsh/skills/liquid-glass-ui/`；把 `install.ps1`、`vendor/`、`templates/` 放到 `<工作区>/liquid-glass-kit/`；给 `-ProjectDir` 时顺手装进那个项目。之后在该工作区开新会话，输入 `/` 就能看到 `/liquid-glass-ui`。

## 三个必须知道的坑

1. `tsconfig.json` 的 `target` 不能低于 `ES2022`：引擎用了带 `s` 标志的正则，ES2017 下 `next build` 直接报错。
2. `components/liquid-glass/` 必须原样保留，并让 eslint 忽略它：那里有会触发 `prefer-const` 的写法，改它则视觉走形。
3. `.ps1` 保持纯 ASCII：Windows PowerShell 5.1 按本地编码读无 BOM 文件，中文会让脚本语法崩。

前两条 `install.ps1` 自动处理；换机器重装依赖后又报错，重跑一次即可。

## 版本与验证

- 组件取自 `https://liquidglass.onemorethink.dev/r/liquid-glass.json`，CLI 固定 `shadcn@4.24.1`（别用 `@latest`）。
- 已验证：全新 Next.js 15.5.31 / React 19.1.0 / Tailwind v4 项目上，在线安装与 `-Offline` 安装两条路径都装出 38 个文件，`npm run build` 通过；原件（deploy-glass）浏览器实测三态正常。
