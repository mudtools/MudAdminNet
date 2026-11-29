<script setup lang="ts">
import type { ProfileBinding } from './types';

import { formatDateTime } from '@mud/foundation';
import { Button, Card, Empty, Popconfirm, Spin, Tag } from 'antdv-next';

interface Props {
  bindings?: ProfileBinding[];
  error?: string;
  loading?: boolean;
  unbindingIds?: string[];
}

withDefaults(defineProps<Props>(), {
  bindings: () => [],
  error: '',
  loading: false,
  unbindingIds: () => [],
});

const emit = defineEmits<{
  refresh: [];
  unbind: [binding: ProfileBinding];
}>();
</script>

<template>
  <Card title="渠道绑定">
    <template #extra>
      <Button
        :disabled="loading || unbindingIds.length > 0"
        size="small"
        type="link"
        @click="emit('refresh')"
      >
        刷新
      </Button>
    </template>
    <Spin :spinning="loading">
      <Empty v-if="error" :description="error" />
      <Empty
        v-else-if="!loading && bindings.length === 0"
        description="暂未绑定第三方账号"
      />
      <div
        v-for="binding in bindings"
        :key="binding.id"
        class="border-border flex flex-col gap-3 border-b py-4 last:border-b-0 sm:flex-row sm:items-center sm:justify-between"
      >
        <div class="flex min-w-0 items-center gap-3">
          <Tag>{{ binding.sourceLabel }}</Tag>
          <div class="min-w-0">
            <div class="truncate font-medium">
              {{ binding.accountLabel || '已绑定' }}
            </div>
            <div class="text-muted-foreground truncate text-sm">
              {{ formatDateTime(binding.createTime) || '绑定时间未知' }}
            </div>
          </div>
        </div>
        <Popconfirm
          :disabled="unbindingIds.includes(binding.id)"
          :title="`确认解除${binding.sourceLabel}绑定？`"
          @confirm="emit('unbind', binding)"
        >
          <Button
            danger
            :disabled="unbindingIds.includes(binding.id)"
            :loading="unbindingIds.includes(binding.id)"
            size="small"
            type="link"
          >
            解除绑定
          </Button>
        </Popconfirm>
      </div>
    </Spin>
  </Card>
</template>
