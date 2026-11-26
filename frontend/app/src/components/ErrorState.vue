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
  align-items: center;
  display: flex;
  justify-content: center;
  min-height: 45vh;
  padding: 24px;
}
.actions {
  align-items: center;
  display: flex;
  flex-direction: column;
  gap: 14px;
  text-align: center;
}
.hint {
  color: var(--van-text-color-2);
  font-size: 13px;
  line-height: 1.6;
  max-width: 280px;
}
.retry-button {
  align-items: center;
  background: var(--van-primary-color);
  border: 0;
  border-radius: 6px;
  color: #fff;
  display: inline-flex;
  font-size: 14px;
  gap: 5px;
  min-height: 38px;
  padding: 0 20px;
}
</style>
