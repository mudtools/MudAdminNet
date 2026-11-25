<script setup lang="ts">
import type { AiPendingAttachment } from '../hooks/use-ai-attachments';

import { Spin, Tag, Tooltip } from 'antdv-next';

defineProps<{ item: AiPendingAttachment }>();
const emit = defineEmits<{ remove: [uid: string] }>();
</script>

<template>
  <Tooltip :title="item.error || item.name">
    <Tag
      :color="
        item.status === 'error'
          ? 'red'
          : item.kind === 'image'
            ? 'blue'
            : 'default'
      "
      :closable="true"
      class="max-w-[220px] truncate"
      @close="emit('remove', item.uid)"
    >
      <Spin v-if="item.status === 'uploading'" size="small" />
      <span class="truncate">{{ item.name }}</span>
    </Tag>
  </Tooltip>
</template>
