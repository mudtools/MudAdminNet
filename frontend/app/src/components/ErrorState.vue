<script setup lang="ts">
import { Empty, Icon } from '@/adapters/mobile-ui';

withDefaults(
  defineProps<{
    message?: string;
    offline?: boolean;
  }>(),
  {
    message: '页面加载失败，请稍后重试。',
    offline: false,
  },
);

defineEmits<{ retry: [] }>();
</script>

<template>
  <div class="error-state" role="alert">
    <Empty
      :image="offline ? 'network' : 'error'"
      :description="offline ? '网络连接已断开' : message"
    >
      <div class="actions">
        <span class="hint">{{
          offline ? '恢复网络后可点击重试，已填写内容不会丢失。' : message
        }}</span>
        <button class="retry-button" type="button" @click="$emit('retry')">
          <Icon name="replay" />
          重新加载
        </button>
      </div>
    </Empty>
  </div>
</template>

<style scoped>
.error-state {
  display: flex;
  align-items: center;
  justify-content: center;
  min-height: 45vh;
  padding: 24px;
}

.actions {
  display: flex;
  flex-direction: column;
  gap: 14px;
  align-items: center;
  text-align: center;
}

.hint {
  max-width: 280px;
  font-size: 13px;
  line-height: 1.6;
  color: var(--van-text-color-2);
}

.retry-button {
  display: inline-flex;
  gap: 5px;
  align-items: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  padding: 0 20px;
  font-size: 14px;
  color: #fff;
  background: var(--van-primary-color);
  border: 0;
  border-radius: 6px;
}
</style>
