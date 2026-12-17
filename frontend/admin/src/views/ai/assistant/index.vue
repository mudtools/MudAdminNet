<script setup lang="ts">
import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { Page } from '@/components';
import { AiDialog } from '@mud/ai/views';

import { useAdminAiPlatform } from './platform';

/**
 * 管理端「AI 对话」页（薄外壳）：
 * 对话逻辑与视图在 `@mud/ai`，这里只提供管理端页面外壳与平台能力（权限/弹窗/上传/主题）。
 * 背景装饰沿用「AI 用量」面板的视觉语言（呼吸光斑 + 淡色图标水印），仅影响本页。
 * 支持 query.prompt 深链预置上下文（如调度中心「问 AI」携带任务/日志事实）。
 */
const route = useRoute();
const platform = useAdminAiPlatform();

const initialPrompt = computed(() => {
  const value = route.query.prompt;
  return typeof value === 'string' && value.trim() ? value : null;
});
</script>

<template>
  <Page :auto-content-height="true">
    <div class="relative h-full min-h-0 overflow-hidden">
      <div
        class="bg-primary/5 pointer-events-none absolute -top-24 -right-20 size-72 animate-pulse rounded-full blur-3xl"
      ></div>
      <div
        class="bg-primary/5 pointer-events-none absolute -bottom-28 -left-24 size-80 rounded-full blur-3xl"
      ></div>
      <span
        class="icon-[lucide--bot] text-primary/5 pointer-events-none absolute top-1/3 left-2 size-40"
      ></span>
      <span
        class="icon-[lucide--sparkles] text-primary/5 pointer-events-none absolute right-4 bottom-2 size-56"
      ></span>
      <div class="relative z-10 h-full min-h-0">
        <AiDialog :initial-prompt="initialPrompt" :platform="platform" />
      </div>
    </div>
  </Page>
</template>
