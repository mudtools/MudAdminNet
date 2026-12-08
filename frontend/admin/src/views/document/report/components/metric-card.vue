<script setup lang="ts">
import { computed } from 'vue';

import { VbenCountToAnimator } from '@mud/ui/adapter';

type MetricColor = 'destructive' | 'primary' | 'success' | 'warning';

interface Props {
  color?: MetricColor;
  icon: string;
  label: string;
  value: number | string;
}

defineOptions({ name: 'DocumentReportMetricCard' });

const props = withDefaults(defineProps<Props>(), {
  color: 'primary',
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
    class="card-box group hover:shadow-float relative overflow-hidden p-5 transition-all duration-300 hover:-translate-y-1"
  >
    <div
      class="pointer-events-none absolute -top-8 -right-8 size-28 rounded-full opacity-10 transition-transform duration-500 group-hover:scale-150"
      :class="palette.halo"
    ></div>

    <div class="relative flex items-start justify-between gap-3">
      <div class="min-w-0 flex-1">
        <p class="text-muted-foreground mb-2 truncate text-sm">{{ label }}</p>
        <div class="text-2xl font-bold tabular-nums">
          <VbenCountToAnimator
            v-if="isNumeric"
            :duration="1200"
            :end-val="numericValue"
            transition="easeOutCubic"
          />
          <span v-else>{{ value }}</span>
        </div>
      </div>

      <div
        class="flex-center size-11 shrink-0 rounded-xl text-white shadow-sm transition-transform duration-300 group-hover:scale-110 group-hover:-rotate-6"
        :class="palette.bg"
      >
        <span class="size-5" :class="icon"></span>
      </div>
    </div>
  </div>
</template>
