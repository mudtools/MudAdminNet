<script setup lang="ts">
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { $t as t } from '@/locales';

defineProps<{
  /** 配置加载成功但没有可用模型：空态 */
  disabled: boolean;
  /** 配置加载失败：错误态（可带离线原因） */
  error: string;
  /** 配置加载中：骨架屏 */
  loading: boolean;
  /** 是否离线，决定错误态文案与重试按钮 */
  offline: boolean;
}>();

const emit = defineEmits<{
  (event: 'retry'): void;
}>();
</script>

<template>
  <div v-if="loading" class="ai-state">
    <MudSkeleton :rows="5" variant="list" />
  </div>
  <MudErrorState
    v-else-if="error"
    :message="error"
    :offline="offline"
    @retry="emit('retry')"
  />
  <div v-else-if="disabled" class="ai-state">
    <MudEmptyState
      :description="t('pages.app.ai.pageState.description')"
      icon="chat-o"
      :title="t('pages.app.ai.pageState.title')"
    />
  </div>
  <slot v-else />
</template>
