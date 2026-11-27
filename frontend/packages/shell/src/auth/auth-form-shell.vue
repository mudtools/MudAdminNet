<script setup lang="ts">
import { Alert, Spin } from 'antdv-next';

interface Props {
  /** 错误提示 */
  error?: string;
  /** 信息提示（error 优先） */
  info?: string;
  /** 是否处于加载中（入口配置等） */
  loading?: boolean;
}

withDefaults(defineProps<Props>(), {
  error: '',
  info: '',
  loading: false,
});
</script>

<template>
  <Spin :spinning="loading">
    <Alert v-if="error" class="mb-4" show-icon :message="error" type="error" />
    <Alert
      v-else-if="info"
      class="mb-4"
      show-icon
      :message="info"
      type="info"
    />
    <slot></slot>
  </Spin>
</template>
