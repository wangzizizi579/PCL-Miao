---
name: liquid-glass-ui
description: 在 React 项目里装并使用 Liquid Glass UI（玻璃拟态组件库，WebGL2 绘制，MIT）：玻璃按钮、一个异步动作按钮（Deploy/Publish/Subscribe，带 Deploying 与 Deployed 状态）、玻璃标签页、玻璃输入框、玻璃弹层等。用户说「装玻璃按钮」「加 Liquid Glass」「做个 Deploy 按钮显示 Deploying/Deployed」「玻璃拟态 UI」「用那个 liquidglass 组件库」时用。
---

# Liquid Glass UI（liquid-glass-ui）

把 Liquid Glass UI 装进一个 React 项目，并按它的规矩用起来。组件是 copy-paste 型（shadcn registry）：装进来就是源码，之后只按 props 和 class 定制，不改内部实现。

## 入口

- 用户要给现有项目加玻璃按钮 / 玻璃控件（Deploy、Publish、订阅、确认这类最常用）时，走这里。
- 目标项目需要 React 19 + Tailwind CSS v4 + 指向源码目录的 `@/` 别名（Next.js、Vite、React Router 都行）。不满足先说明，别硬塞。
- 工作区里配套的 kit：`liquid-glass-kit/install.ps1`（一键装）、`liquid-glass-kit/vendor/liquid-glass/`（38 个组件的离线副本）、`liquid-glass-kit/templates/deploy-button.tsx`（Deploy 按钮模板）。拿到的是打包目录时，路径就是那个目录本身。

## 步骤

1. **确认项目条件**：读 `package.json` 看 `react` 是否 19、`tailwindcss` 是否 4；读 `tsconfig.json` 看 `paths` 里有没有 `@/*`。
2. **安装**：
   ```powershell
   powershell -ExecutionPolicy Bypass -File liquid-glass-kit\install.ps1 -ProjectDir <项目根>
   ```
   它做四件事：装 38 个组件、装 `@ui-sdk/core` 和 `@ui-sdk/react`、把 `tsconfig` 的 `target` 修到 ES2022、把该目录加进 eslint `ignores`。没网或 CLI 失败时加 `-Offline`（从 `vendor/` 复制）；已装过要覆盖加 `-Force`；依赖自己管就加 `-NoDeps`。
3. **不改 `components/liquid-glass/` 里的任何文件**：外观靠组件内部常量，改了就和对不齐；定制只走 `className`、`bg-*`、`text-*`、`--glass-tint` 和 props。
4. **按动词选组件**，一个动词一个组件：按下 GlassButton、一次异步提交 GlassActionButton、切换视图 GlassTabs、开关 Switch、勾选 Checkbox、滑动确认 GlassSlideToConfirm、下拉 GlassSelect、弹窗 GlassDialog、提示 GlassToaster。
5. **写异步动作按钮**（最常用）：放在 `'use client'` 组件里，`onAction` 返回 Promise，pending 就一直持续到它 settle：

   ```tsx
   <GlassActionButton
     size="lg"
     material="tinted"
     className="bg-[#0a6cff] text-white"
     pendingLabel="Deploying…"
     successLabel="Deployed"
     onAction={() => wait(1600)}
   >
     Deploy
   </GlassActionButton>
   ```

   对勾是组件自己画的，`successLabel` 只写文字，别在字符串里再加 ✓（会出两个勾）。失败给 `errorLabel` + `onActionError`；要几秒后复原给 `resetAfter`。
6. **给玻璃留背景**：玻璃折射身后的颜色；纯平色面板上 clear 玻璃只是一颗灰药丸——那里用 `material="tinted"` 配一个 `bg-*`，想要真折射就在下层放渐变或图片。
7. **布局按它的规矩**：一行控件同高（40px 用 `md`，48px 用 `lg`）；独立玻璃按钮之间至少 8px；`GlassActionButton` 一个屏幕只放一个；面板用普通 div，别拿 GlassCard 当布局容器。
8. **验证**：`npm run build` 通过；起 dev 服务在浏览器点一次，确认 idle → pending（`aria-busy="true"`、状态区 "Deploying…"）→ success（`aria-disabled`、状态区 "Deployed"），玻璃确实画出来了。截图或 DOM 断言过再算完成。

## 容易出错的地方

- **`next build` 报 This regular expression flag is only available when targeting 'es2018' or later**：`tsconfig.json` 的 `target` 还是 ES2017，改成 ES2022。重装 node_modules 或重建脚手架会把它打回 ES2017。
- **`next build` 在 liquid-glass 目录里报 prefer-const / no-unused-vars**：那是厂商代码，不要改它，把目录加进 `eslint.config.mjs` 的 `ignores`。
- **构建报找不到 `@ui-sdk/core` / `@ui-sdk/react`**：交互状态来自这两个包，`install.ps1` 会装；用 `-NoDeps` 时得自己装。
- **脚本改成中文后 PowerShell 报字符串没闭合**：Windows PowerShell 5.1 按本地编码读无 BOM 的 `.ps1`，中文会变乱码。脚本保持纯 ASCII，中文只写进 Markdown。
- **按钮在纯色卡片上像灰药丸**：clear 玻璃没东西可折射，换 `material="tinted"` + `bg-*`。
- **同一屏放两个 GlassActionButton**：液滴是这套库唯一的 gooey 效果，重复显廉价；第二个改用 GlassButton。
- **在服务端组件里直接用**：`onAction` 是函数，必须放进 `'use client'` 组件。
- **改了 `components/liquid-glass/` 里的文件**：换机器或重装就被覆盖，视觉也会走形。

## 怎样算办成

- 组件落在项目的 `src/components/liquid-glass/`（非 src 布局则 `components/liquid-glass/`），38 个文件齐全。
- `npm run build` 通过，没有 target、lint 或依赖报错。
- 浏览器实测三态文字与 aria 都对，玻璃确实绘制出来（没退回成 CSS 平按钮）。
- 回答里说的控件名、props、文件路径与实际一致。

## 什么时候停下交给用户

- 项目不是 React 19 / Tailwind v4，或没有 `@/` 别名——先说清要改什么，等确认再动。
- 用户要在 Vue / Svelte / Solid / Angular 里用——这套库目前只有 React 版。
- 要做整屏界面（编辑器、仪表盘）而不是一个控件——先讲清布局方案（面板是普通元素，玻璃只给控件），别直接堆组件。
- 构建或实测失败又查不出原因——如实说哪一步没过，不要声称已装好。
