<script setup lang="ts">
import type { ClassType } from '@mud/foundation';

import { computed, useSlots } from 'vue';

import { cn } from '@mud/foundation';
import { Button } from 'antdv-next';

import VbenTooltip from './tooltip.vue';

interface Props {
  class?: ClassType;
  disabled?: boolean;
  tooltip?: string;
  tooltipDelayDuration?: number;
  tooltipSide?: 'bottom' | 'left' | 'right' | 'top';
}

const props = withDefaults(defineProps<Props>(), {
  disabled: false,
  tooltipDelayDuration: 200,
  tooltipSide: 'bottom',
});

const emit = defineEmits<{ click: [event: MouseEvent] }>();

const slots = useSlots();
const showTooltip = computed(() => !!slots.tooltip || !!props.tooltip);
</script>

<template>
  <Button
    v-if="!showTooltip"
    type="text"
    shape="circle"
    :disabled="disabled"
    :class="cn('flex-center !text-lg', props.class)"
    @click="emit('click', $event)"
  >
    <slot></slot>
  </Button>

  <VbenTooltip
    v-else
    :delay-duration="tooltipDelayDuration"
    :side="tooltipSide"
  >
    <template #trigger>
      <Button
        type="text"
        shape="circle"
        :disabled="disabled"
        :class="cn('flex-center !text-lg', props.class)"
        @click="emit('click', $event)"
      >
        <slot></slot>
      </Button>
    </template>
    <slot v-if="slots.tooltip" name="tooltip"></slot>
    <template v-else>{{ tooltip }}</template>
  </VbenTooltip>
</template>
