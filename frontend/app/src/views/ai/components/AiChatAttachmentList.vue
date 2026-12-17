<script setup lang="ts">
import type { AiPendingAttachment } from '@mud/core/ai';

import { Icon } from '@/adapters/mobile-ui';

const { items, labelOf } = defineProps<{
  items: AiPendingAttachment[];
  /** 上传中显示进度文案，由附件组合式函数提供，避免展示规则两端漂移 */
  labelOf: (item: AiPendingAttachment) => string;
}>();

const emit = defineEmits<{
  (event: 'remove', uid: string): void;
  (event: 'retry', uid: string): void;
}>();
</script>

<template>
  <div v-if="items.length" class="ai-attachments">
    <div
      v-for="item in items"
      :key="item.uid"
      class="ai-attachment"
      :class="{ 'ai-attachment--error': item.status === 'error' }"
    >
      <Icon
        :name="item.kind === 'image' ? 'photo-o' : 'description'"
        size="14"
      />
      <span class="ai-attachment__name">{{ labelOf(item) }}</span>
      <button
        v-if="item.status === 'error'"
        class="ai-attachment__btn"
        :aria-label="`重试上传 ${item.name}`"
        type="button"
        @click="emit('retry', item.uid)"
      >
        重试
      </button>
      <button
        class="ai-attachment__btn"
        :aria-label="`移除附件 ${item.name}`"
        type="button"
        @click="emit('remove', item.uid)"
      >
        <Icon name="cross" size="12" />
      </button>
    </div>
  </div>
</template>
