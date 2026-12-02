<script setup lang="ts">
import type { AiPendingAttachment } from '@mud/core/ai';

import {
  FileImageOutlined,
  FileTextOutlined,
  LoadingOutlined,
  RedoOutlined,
} from '@antdv-next/icons';
import { Tag, Tooltip } from 'antdv-next';

const props = defineProps<{ item: AiPendingAttachment }>();
const emit = defineEmits<{ remove: [uid: string]; retry: [uid: string] }>();

/** 上传中显示进度（底层不支持进度时为 0，只显示文件名） */
function label(item: AiPendingAttachment) {
  if (item.status === 'uploading' && item.progress > 0) {
    return `${item.progress}%`;
  }
  return item.name;
}

function handleClick() {
  // 失败条目点击即重试：10MB 内不需要重选文件
  if (props.item.status === 'error') {
    emit('retry', props.item.uid);
  }
}
</script>

<template>
  <Tooltip
    :title="
      item.status === 'error'
        ? `${item.error || '附件上传失败'}（点击重试）`
        : item.name
    "
  >
    <Tag
      class="max-w-[220px] truncate" :class="[
        item.status === 'error' ? 'cursor-pointer' : '',
      ]"
      :closable="true"
      :color="
        item.status === 'error'
          ? 'red'
          : item.kind === 'image'
            ? 'blue'
            : 'default'
      "
      @click="handleClick"
      @close="emit('remove', item.uid)"
    >
      <template #icon>
        <LoadingOutlined v-if="item.status === 'uploading'" spin />
        <RedoOutlined v-else-if="item.status === 'error'" />
        <FileImageOutlined v-else-if="item.kind === 'image'" />
        <FileTextOutlined v-else />
      </template>
      <span class="truncate">{{ label(item) }}</span>
    </Tag>
  </Tooltip>
</template>
