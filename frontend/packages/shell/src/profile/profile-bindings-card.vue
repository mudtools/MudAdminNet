<script setup lang="ts">
import type { ProfileBinding } from './types';

import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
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

const { t: $t } = useI18n();
</script>

<template>
  <Card :title="$t('profile.bindings')">
    <template #extra>
      <Button
        :disabled="loading || unbindingIds.length > 0"
        size="small"
        type="link"
        @click="emit('refresh')"
      >
        {{ $t('profile.refresh') }}
      </Button>
    </template>
    <Spin :spinning="loading">
      <Empty v-if="error" :description="error" />
      <Empty
        v-else-if="!loading && bindings.length === 0"
        :description="$t('profile.emptyBindings')"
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
              {{ binding.accountLabel || $t('profile.bound') }}
            </div>
            <div class="text-muted-foreground truncate text-sm">
              {{
                formatDateTime(binding.createTime) ||
                $t('profile.bindTimeUnknown')
              }}
            </div>
          </div>
        </div>
        <Popconfirm
          :disabled="unbindingIds.includes(binding.id)"
          :title="$t('profile.unbindConfirm', { source: binding.sourceLabel })"
          @confirm="emit('unbind', binding)"
        >
          <Button
            danger
            :disabled="unbindingIds.includes(binding.id)"
            :loading="unbindingIds.includes(binding.id)"
            size="small"
            type="link"
          >
            {{ $t('profile.unbind') }}
          </Button>
        </Popconfirm>
      </div>
    </Spin>
  </Card>
</template>
