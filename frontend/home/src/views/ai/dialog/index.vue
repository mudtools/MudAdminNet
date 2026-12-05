<script setup lang="ts">
import type { AiDialogPlatform } from '@mud/ai/views';

import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { AiDialog } from '@mud/ai/views';
import { Page } from '@mud/ui/business';

import { useBizAiPlatform } from '../platform';

/**
 * 业务端「AI 对话」（docs/需求说明-05-AI.md）：
 * 视图与状态机全部来自 `@mud/ai` + `@mud/core/ai`，本页只提供业务端外壳与平台能力。
 * 平台能力与知识库内问答面板共用 `useBizAiPlatform`。
 */
const route = useRoute();
const platform: AiDialogPlatform = useBizAiPlatform();

/** 知识库页「用 AI 提问」带 `agentId` 进入时预选对应智能体 */
const initialAgentId = computed(() => {
  const value = route.query.agentId;
  return Array.isArray(value) ? value[0] : value;
});
</script>

<template>
  <Page
    auto-content-height
    content-class="flex min-h-0 flex-col"
    :description="$t('pages.home.extra.ai.dialog.description')"
    icon="icon-[lucide--bot]"
    :title="$t('pages.home.extra.ai.dialog.title')"
  >
    <AiDialog :initial-agent-id="initialAgentId" :platform="platform" />
  </Page>
</template>
