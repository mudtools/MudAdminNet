<script setup lang="ts">
import { IconifyIcon } from '@mud/ui/icons';
import { Card } from 'antdv-next';

defineOptions({ name: 'EntityCard' });

const props = withDefaults(
  defineProps<{
    /** 描述文案，超两行截断；为空不渲染 */
    description?: string;
    /** 身份区图标；不传且未使用 identity 插槽时不渲染身份区 */
    icon?: string;
    /** meta 标签列宽，通过 CSS 变量传递给 EntityCardField */
    metaLabelWidth?: string;
    /** 是否勾选（边框高亮，与表格勾选态共用） */
    selected?: boolean;
    /** 身份区副标题（标识 / key），同时作为 tooltip */
    subtitle?: string;
    /** 身份区主标题 */
    title?: string;
  }>(),
  {
    description: '',
    icon: '',
    metaLabelWidth: '72px',
    selected: false,
    subtitle: '',
    title: '',
  },
);

defineSlots<{
  /** 底部操作区 */
  actions?: () => any;
  /** 身份行右侧区（发布版本、启停开关等） */
  corner?: () => any;
  /** 身份区整块替换 */
  identity?: () => any;
  /** 信息栅格内容，通常由 EntityCardField 组成 */
  meta?: () => any;
  /** 正文预览（如提示词内容），与 description 二选一 */
  preview?: () => any;
  /** 副标题富文本替换（如混排字体） */
  subtitle?: () => any;
  /** 身份行下方的标签区（状态、来源、类型等），支持交互控件 */
  tags?: () => any;
}>();
</script>

<template>
  <Card
    class="entity-card group relative overflow-hidden transition-colors"
    size="small"
    :class="selected ? 'border-primary' : ''"
    :styles="{
      body: { display: 'flex', flexDirection: 'column', height: '100%' },
    }"
  >
    <div class="flex h-full flex-col gap-2.5">
      <div
        v-if="title || $slots.identity || $slots.corner"
        class="flex items-start gap-2.5"
      >
        <slot name="identity">
          <div v-if="title" class="flex min-w-0 flex-1 items-center gap-2.5">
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
        <span
          v-if="$slots.corner"
          class="ml-auto flex shrink-0 items-center gap-1.5"
        >
          <slot name="corner"></slot>
        </span>
      </div>

      <div v-if="$slots.tags" class="flex flex-wrap items-center gap-1.5">
        <slot name="tags"></slot>
      </div>

      <p
        v-if="description"
        class="text-muted-foreground line-clamp-2 text-xs leading-5"
        :title="description"
      >
        {{ description }}
      </p>
      <slot name="preview"></slot>

      <div
        v-if="$slots.meta || $slots.actions"
        class="mt-auto flex flex-col gap-2.5"
      >
        <div
          v-if="$slots.meta"
          class="entity-card__meta flex flex-1 flex-col gap-1.5 border-t pt-2 text-xs"
          :style="{ '--entity-card-label-width': props.metaLabelWidth }"
        >
          <slot name="meta"></slot>
        </div>
        <div
          v-if="$slots.actions"
          class="flex items-center justify-end border-t pt-1.5"
        >
          <slot name="actions"></slot>
        </div>
      </div>
    </div>
  </Card>
</template>
