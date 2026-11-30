<script setup lang="ts">
import type { AiDialogPlatform } from '@mud/ai/views';

import { BIZ_API_BASE_URL } from '@/config';
import { runtime } from '@/runtime';
import { AiDialog } from '@mud/ai/views';
import { createAiApi } from '@mud/core/ai';
import { Page } from '@mud/ui/business';

/**
 * 业务端「AI 对话」（docs/ai-dialog-multiclient-enhancement-plan.md §4.8）：
 * 视图与状态机全部来自 `@mud/ai` + `@mud/core/ai`，本页只提供业务端外壳与平台能力。
 * 模型治理入口在业务端不可用，故 openModelConfig 不提供（对应按钮自动隐藏）。
 */
const platform: AiDialogPlatform = {
  api: createAiApi(runtime.http),
  streamUrl: `${BIZ_API_BASE_URL}/ai/chat/stream`,
  getAccessToken: () => runtime.session.accessToken,
  getClientId: () => runtime.clientId,
  onUnauthorized: () => runtime.handleUnauthorized(),
  // 业务端不接全局 modal：切换会清空上下文，用浏览器确认框显式阻止误操作
  confirm: (options) =>
    Promise.resolve(
      globalThis.confirm(`${options.title}\n\n${options.content}`),
    ),
  // 业务端一律不具备治理权限；对话能力本身由菜单/权限码在服务端把关
  hasPermission: () => false,
};
</script>

<template>
  <Page
    description="可查询制度、流程与知识库资料，也可以直接向智能体提问"
    icon="icon-[lucide--bot]"
    title="AI 对话"
  >
    <AiDialog :platform="platform" />
  </Page>
</template>
