<template>
  <VanPullRefresh
    :model-value="modelValue"
    :disabled="disabled"
    :head-height="headHeight"
    :pulling-text="pullingText"
    :loosing-text="loosingText"
    :loading-text="loadingText"
    :success-text="successText"
    :pull-distance="pullDistance"
    :success-duration="successDuration"
    :animation-duration="animationDuration"
    @update:model-value="emit('update:modelValue', $event)"
    @refresh="handleRefresh"
  >
    <slot />
  </VanPullRefresh>
</template>

<script setup lang="ts">
import { nextTick } from 'vue';
import { PullRefresh as VanPullRefresh } from 'vant/es/pull-refresh';
import type { MobilePullRefreshProps } from '../types';

const props = withDefaults(
  defineProps<MobilePullRefreshProps>(),
  {
    modelValue: false,
    disabled: false,
    headHeight: 50,
    pullingText: '下拉即可刷新...',
    loosingText: '释放即可刷新...',
    loadingText: '刷新中...',
    successText: '刷新成功',
    successDuration: 500,
  },
);

const emit = defineEmits<{
  'update:modelValue': [refreshing: boolean];
  refresh: [];
}>();

async function handleRefresh() {
  emit('refresh');
  try {
    await props.onRefresh?.();
    emit('update:modelValue', false);
  } catch (error) {
    emit('update:modelValue', false);
    await nextTick();
    throw error;
  }
}
</script>
