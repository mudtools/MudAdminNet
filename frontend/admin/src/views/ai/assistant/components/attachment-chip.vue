<script setup lang="ts">
import type { AiPendingAttachment } from '../hooks/use-ai-attachments';

import {
  ExclamationCircleOutlined,
  FileImageOutlined,
  FileTextOutlined,
  LoadingOutlined,
} from '@antdv-next/icons';
import { Tag, Tooltip } from 'antdv-next';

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
      <template #icon>
        <LoadingOutlined v-if="item.status === 'uploading'" spin />
        <ExclamationCircleOutlined v-else-if="item.status === 'error'" />
        <FileImageOutlined v-else-if="item.kind === 'image'" />
        <FileTextOutlined v-else />
      </template>
      <span class="truncate">{{ item.name }}</span>
    </Tag>
  </Tooltip>
</template>
