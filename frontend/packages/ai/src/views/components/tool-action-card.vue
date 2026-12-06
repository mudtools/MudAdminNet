<script setup lang="ts">
import type { AiPendingAction } from '@mud/contracts/ai';

import { computed } from 'vue';

import { FileTextOutlined } from '@antdv-next/icons';
import { Button, Tag } from 'antdv-next';

/**
 * 文档提案确认卡片（M4 提议 + 确认）：
 * 模型只能提议，写入必须由用户在此显式确认；确认/取消都走服务端端点。
 */
const props = defineProps<{
  action: AiPendingAction;
  loading?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [];
}>();

const formatLabel = computed(() =>
  props.action.format === 'xlsx' ? 'Excel' : 'Word',
);
</script>

<template>
  <div
    class="bg-card flex flex-col gap-2 rounded-lg border border-dashed px-3 py-2"
  >
    <div class="flex items-center gap-2 text-sm font-medium">
      <FileTextOutlined />
      <span class="truncate">{{ action.title }}</span>
      <Tag class="ml-auto">{{ formatLabel }}</Tag>
    </div>
    <div class="text-muted-foreground text-xs leading-5">
      {{ action.summary }}
    </div>
    <div class="flex items-center justify-end gap-2">
      <Button :disabled="loading" size="small" @click="emit('cancel')">
        取消
      </Button>
      <Button
        :loading="loading"
        size="small"
        type="primary"
        @click="emit('confirm')"
      >
        确认生成
      </Button>
    </div>
  </div>
</template>
