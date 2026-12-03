<script setup lang="ts">
import { Page } from '@/components';
import { AiDialog } from '@mud/ai/views';

import { useAdminAiPlatform } from './platform';

/**
 * 管理端「AI 对话」页（薄外壳）：
 * 对话逻辑与视图在 `@mud/ai`，这里只提供管理端页面外壳与平台能力（权限/弹窗/上传/主题）。
 */
const platform = useAdminAiPlatform();
</script>

<template>
  <Page :auto-content-height="true">
    <AiDialog :platform="platform" />
  </Page>
</template>
