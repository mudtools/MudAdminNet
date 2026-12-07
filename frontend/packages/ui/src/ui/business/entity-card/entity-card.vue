<script setup lang="ts">
import type { EntityCardTone } from './types';

import { computed } from 'vue';

import { IconifyIcon } from '@mud/ui/icons';
import { Card } from 'antdv-next';

defineOptions({ name: 'EntityCard' });

const props = withDefaults(
  defineProps<{
    /** 直接指定光晕类名（如按文件类型动态着色），优先于 tone */
    accent?: string;
    /** 描述文案，超两行截断；为空不渲染 */
    description?: string;
    /** 身份区图标；不传且未使用 identity 插槽时不渲染身份区 */
    icon?: string;
    /** 是否勾选（边框高亮，与表格勾选态共用） */
    selected?: boolean;
    /** 身份区副标题（标识 / key），同时作为 tooltip */
    subtitle?: string;
    /** 身份区主标题 */
    title?: string;
    /** 光晕色：关闭态灰、启用态绿、类型色等由业务语义映射 */
    tone?: EntityCardTone;
  }>(),
  {
    accent: '',
    description: '',
    icon: '',
    selected: false,
    subtitle: '',
    title: '',
    tone: 'blue',
  },
);

defineSlots<{
  /** 底部操作区 */
  actions?: () => any;
  /** 顶部右侧区（发布版本、启停开关等） */
  corner?: () => any;
  /** 身份区整块替换 */
  identity?: () => any;
  /** 信息栅格内容，通常由 EntityCardField 组成 */
  meta?: () => any;
  /** 正文预览（如提示词内容），与 description 二选一 */
  preview?: () => any;
  /** 副标题富文本替换（如混排字体） */
  subtitle?: () => any;
  /** 顶部标签区（状态、来源、类型等），与 corner 同排 */
  tags?: () => any;
}>();

// 完整类名显式声明，保证 Tailwind 能扫描生成
const TONE_CLASS: Record<EntityCardTone, string> = {
  amber: 'bg-amber-500/10',
  blue: 'bg-blue-500/10',
  emerald: 'bg-emerald-500/10',
  purple: 'bg-purple-500/10',
  sky: 'bg-sky-500/10',
  zinc: 'bg-zinc-500/10',
};

const surface = computed(
  () => props.accent || TONE_CLASS[props.tone] || TONE_CLASS.blue,
);
</script>

<template>
  <Card
    class="group relative overflow-hidden transition-colors"
    size="small"
    :class="selected ? 'border-primary' : ''"
    :styles="{
      body: { display: 'flex', flexDirection: 'column', height: '100%' },
    }"
  >
    <!-- 两层同心圆光晕，悬停放大（纯装饰，不参与交互与读屏） -->
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-14 -right-14 size-36 rounded-full transition-transform duration-500 group-hover:scale-150 motion-reduce:transition-none"
      :class="surface"
    ></span>
    <span
      aria-hidden="true"
      class="pointer-events-none absolute -top-6 -right-6 size-20 rounded-full transition-transform delay-75 duration-500 group-hover:scale-125 motion-reduce:transition-none"
      :class="surface"
    ></span>

    <div class="relative z-10 flex h-full flex-col gap-2.5">
      <div
        v-if="$slots.tags || $slots.corner"
        class="flex flex-wrap items-center gap-1.5"
      >
        <slot name="tags"></slot>
        <span
          v-if="$slots.corner"
          class="ml-auto flex shrink-0 items-center gap-1.5"
        >
          <slot name="corner"></slot>
        </span>
      </div>

      <slot name="identity">
        <div v-if="title" class="flex items-center gap-2.5">
          <span
            class="bg-muted flex size-9 shrink-0 items-center justify-center rounded-lg"
          >
            <IconifyIcon class="size-5" :icon="icon" />
          </span>
          <div class="min-w-0 flex-1">
            <div class="truncate text-sm font-medium" :title="title">
              {{ title }}
            </div>
            <div
              v-if="subtitle || $slots.subtitle"
              class="text-muted-foreground mt-0.5 truncate text-xs"
              :title="subtitle"
            >
              <slot name="subtitle">{{ subtitle }}</slot>
            </div>
          </div>
        </div>
      </slot>

      <p
        v-if="description"
        class="text-muted-foreground line-clamp-2 text-xs leading-5"
        :title="description"
      >
        {{ description }}
      </p>
      <slot name="preview"></slot>

      <div
        v-if="$slots.meta"
        class="grid grid-cols-[64px_minmax(0,1fr)] items-center gap-x-3 gap-y-1.5 border-t pt-2.5 text-xs"
      >
        <slot name="meta"></slot>
      </div>

      <div
        v-if="$slots.actions"
        class="mt-auto flex items-center gap-0.5 border-t pt-1.5"
      >
        <slot name="actions"></slot>
      </div>
    </div>
  </Card>
</template>
