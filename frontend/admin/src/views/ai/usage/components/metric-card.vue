<script setup lang="ts">
import { computed } from 'vue';

import { VbenCountToAnimator } from '@mud/ui/adapter';

type MetricColor = 'destructive' | 'primary' | 'success' | 'warning';

interface Props {
  color?: MetricColor;
  decimals?: number;
  icon: string;
  label: string;
  suffix?: string;
  value: number | string;
  /** 悬浮提示的完整值（紧凑换算后保留精确数） */
  valueTitle?: string;
}

defineOptions({ name: 'AiUsageMetricCard' });

const props = withDefaults(defineProps<Props>(), {
  color: 'primary',
  decimals: 0,
  suffix: '',
  valueTitle: '',
});

// 显式声明完整类名，避免 Tailwind 动态拼接导致样式缺失
const COLOR_MAP: Record<MetricColor, { bg: string; halo: string }> = {
  primary: { bg: 'bg-primary', halo: 'bg-primary' },
  success: { bg: 'bg-success', halo: 'bg-success' },
  warning: { bg: 'bg-warning', halo: 'bg-warning' },
  destructive: { bg: 'bg-destructive', halo: 'bg-destructive' },
};

const palette = computed(() => COLOR_MAP[props.color]);

const isNumeric = computed(
  () => typeof props.value === 'number' && Number.isFinite(props.value),
);

const numericValue = computed(() =>
  isNumeric.value ? (props.value as number) : 0,
);
</script>

<template>
  <div
    class="card-box group hover:shadow-float relative overflow-hidden p-4 transition-all duration-300 hover:-translate-y-1"
  >
    <div
      class="pointer-events-none absolute -top-8 -right-8 size-24 rounded-full opacity-10 transition-transform duration-500 group-hover:scale-150"
      :class="palette.halo"
    ></div>

    <div class="relative flex items-start justify-between gap-2">
      <div class="min-w-0 flex-1">
        <p class="text-muted-foreground truncate text-xs">{{ label }}</p>
        <div
          class="mt-1.5 text-xl font-bold tabular-nums"
          :title="valueTitle || undefined"
        >
          <VbenCountToAnimator
            v-if="isNumeric"
            :decimals="decimals"
            :duration="1200"
            :end-val="numericValue"
            :suffix="suffix"
            transition="easeOutCubic"
          />
          <span v-else>{{ value }}</span>
        </div>
      </div>

      <div
        class="flex-center size-9 shrink-0 rounded-lg text-white shadow-sm transition-transform duration-300 group-hover:scale-110 group-hover:-rotate-6"
        :class="palette.bg"
      >
        <span class="size-4" :class="icon"></span>
      </div>
    </div>
  </div>
</template>
