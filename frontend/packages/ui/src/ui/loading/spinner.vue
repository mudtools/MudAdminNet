<script lang="ts" setup>
import { cn } from '@mud/foundation';

import { VbenSpinner } from '../adapter/index.js';

interface SpinnerProps {
  class?: string;
  /**
   * 最小加载时间
   */
  minLoadingTime?: number;
  /**
   * loading 状态开启
   */
  spinning?: boolean;
}

defineOptions({ name: 'Spinner' });
const props = defineProps<SpinnerProps>();
</script>

<template>
  <div :class="cn('relative min-h-20', props.class)">
    <slot></slot>
    <VbenSpinner
      :min-loading-time="props.minLoadingTime"
      :spinning="props.spinning"
    />
  </div>
</template>
