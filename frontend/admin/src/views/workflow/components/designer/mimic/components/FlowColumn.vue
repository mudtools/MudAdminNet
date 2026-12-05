<script setup lang="ts">
defineOptions({ name: 'FlowColumn' });

withDefaults(
  defineProps<{
    empty?: boolean;
    emptyText?: string;
    /** 顶层存在条件分支时放宽中栏，容纳横向泳道 */
    wide?: boolean;
  }>(),
  {
    empty: false,
    emptyText: '',
    wide: false,
  },
);
</script>

<template>
  <div class="flex h-full min-h-0 flex-1 justify-center overflow-y-auto">
    <div
      class="w-full px-4 py-6"
      :class="wide ? 'max-w-[960px]' : 'max-w-[640px]'"
    >
      <slot />
      <div
        v-if="empty"
        class="text-muted-foreground rounded-lg border border-dashed px-4 py-8 text-center text-sm"
      >
        {{ emptyText || $t('pages.workflow.mimic.flowColumn.emptyText') }}
      </div>
    </div>
  </div>
</template>
