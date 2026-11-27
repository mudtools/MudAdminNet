<script lang="ts" setup>
import { cn } from '@mud/foundation';

import { VbenLoading } from '../adapter/index.js';

interface LoadingProps {
  class?: string;
  /**
   * 最小加载时间
   */
  minLoadingTime?: number;
  /**
   * loading 状态开启
   */
  spinning?: boolean;
  /**
   * 文字
   */
  text?: string;
}

defineOptions({ name: 'Loading' });
const props = defineProps<LoadingProps>();
</script>

<template>
  <div :class="cn('relative min-h-20', props.class)">
    <slot></slot>
    <VbenLoading
      :min-loading-time="props.minLoadingTime"
      :spinning="props.spinning"
      :text="props.text"
    >
      <template v-if="$slots.icon" #icon>
        <slot name="icon"></slot>
      </template>
    </VbenLoading>
  </div>
</template>
