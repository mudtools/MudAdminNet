<script setup lang="ts">
defineOptions({ name: 'FlowColumn' });

withDefaults(
  defineProps<{
    empty?: boolean;
    emptyText?: string;
  }>(),
  {
    empty: false,
    emptyText: '暂未配置流程步骤，点击下方「＋」开始搭建',
  },
);
</script>

<template>
  <div class="flex h-full min-h-0 flex-1 justify-center overflow-y-auto">
    <div class="w-full max-w-[560px] px-4 py-6">
      <slot />
      <div
        v-if="empty"
        class="text-muted-foreground rounded-lg border border-dashed px-4 py-8 text-center text-sm"
      >
        {{ emptyText }}
      </div>
    </div>
  </div>
</template>
