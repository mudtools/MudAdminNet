<script setup lang="ts">
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';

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
      description="请联系管理员在「AI 模型配置」中添加并启用模型。"
      icon="chat-o"
      title="AI 助手暂未就绪"
    />
  </div>
  <slot v-else />
</template>
