'use client'

import { GlassActionButton } from '@/components/liquid-glass'

const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms))

// 一次异步提交：idle 是「Deploy」加一颗浮着的液滴；按下后液滴融进按钮本体，
// 文字变「Deploying…」并在原位转圈；成功后是「Deployed」加组件自己画的对勾，且保持融合状态。
export function DeployButton() {
  return (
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
  )
}
