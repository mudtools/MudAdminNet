<script setup lang="ts">
defineOptions({ name: 'EntityCardField' });

const props = withDefaults(
  defineProps<{
    /** 左侧定宽标签 */
    label: string;
    /** 值是否以等宽字体展示（标识、地址等） */
    mono?: boolean;
    /** 值的纯文本，用于 title 提示；富内容请直接用默认插槽 */
    text?: string;
    /** 值是否换行（多标签场景），默认单行截断 */
    wrap?: boolean;
  }>(),
  {
    mono: false,
    text: '',
    wrap: false,
  },
);
</script>

<template>
  <!-- display: contents：两个 span 直接成为父级信息栅格的子项，少一层包裹 -->
  <div class="contents">
    <span class="text-muted-foreground shrink-0">{{ label }}</span>
    <span v-if="props.wrap" class="flex min-w-0 flex-wrap items-center gap-1">
      <slot>{{ props.text }}</slot>
    </span>
    <span
      v-else
      class="min-w-0 truncate"
      :class="props.mono ? 'font-mono' : ''"
      :title="props.text || undefined"
    >
      <slot>{{ props.text }}</slot>
    </span>
  </div>
</template>
