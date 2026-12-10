<script setup lang="ts">
import type { AiKnowledgeVectorDelete } from '@/api/ai/knowledge/model';

import { computed } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { Button, Empty, Table, Tooltip } from 'antdv-next';

defineProps<{
  hasReprocessAccess: boolean;
  pager: { pageNum: number; pageSize: number; total: number };
  rows: AiKnowledgeVectorDelete[];
}>();

const emit = defineEmits<{
  change: [pagination: { current?: number; pageSize?: number }];
  reset: [row: AiKnowledgeVectorDelete];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const columns = computed(() => [
  {
    dataIndex: 'knowledgeName',
    key: 'knowledgeName',
    title: t('pages.ai.knowledge.columnKnowledge'),
    width: 160,
    ellipsis: true,
  },
  {
    dataIndex: 'fileName',
    key: 'fileName',
    title: t('pages.ai.knowledge.columnFile'),
    ellipsis: true,
  },
  {
    dataIndex: 'provider',
    key: 'provider',
    title: t('pages.ai.knowledge.columnProvider'),
    width: 140,
    ellipsis: true,
  },
  {
    dataIndex: 'failureCount',
    key: 'failureCount',
    title: t('pages.ai.knowledge.columnFailureCount'),
    width: 130,
  },
  {
    key: 'lastError',
    title: t('pages.ai.knowledge.columnFailureReason'),
    width: 240,
    ellipsis: true,
  },
  {
    dataIndex: 'deadLetteredAt',
    key: 'deadLetteredAt',
    title: t('pages.ai.knowledge.columnDeadLetteredAt'),
    width: 170,
  },
  {
    key: 'operations',
    title: t('pages.ai.knowledge.columnOperations'),
    width: 120,
    fixed: 'right' as const,
  },
]);

function permissionTip(allowed: boolean): string {
  return allowed ? '' : t('pages.ai.knowledge.opsNoPermission');
}
</script>

<template>
  <Table
    :columns="columns"
    :data-source="rows"
    :pagination="{
      current: pager.pageNum,
      pageSize: pager.pageSize,
      total: pager.total,
      showSizeChanger: true,
    }"
    row-key="id"
    size="small"
    :scroll="{ x: 1100 }"
    @change="emit('change', $event)"
  >
    <template #bodyCell="{ column, record }">
      <template v-if="column.key === 'knowledgeName'">
        <span class="block truncate">{{ record.knowledgeName }}</span>
      </template>
      <template v-else-if="column.key === 'fileName'">
        <span class="block truncate">
          {{ record.fileName || '—' }}
        </span>
      </template>
      <template v-else-if="column.key === 'provider'">
        <span class="block truncate">{{ record.provider }}</span>
      </template>
      <template v-else-if="column.key === 'failureCount'">
        <span>{{ record.failureCount }}</span>
      </template>
      <template v-else-if="column.key === 'deadLetteredAt'">
        <span>{{ record.deadLetteredAt ?? '—' }}</span>
      </template>
      <template v-else-if="column.key === 'lastError'">
        <Tooltip v-if="record.lastError">
          <template #title>{{ record.lastError }}</template>
          <span class="block truncate text-xs">
            {{ record.lastError }}
          </span>
        </Tooltip>
        <span v-else class="text-muted-foreground">—</span>
      </template>
      <template v-else-if="column.key === 'operations'">
        <Tooltip :title="permissionTip(record.canReset)">
          <span>
            <Button
              size="small"
              type="link"
              :disabled="!hasReprocessAccess || !record.canReset"
              @click="emit('reset', record)"
            >
              {{ $t('pages.ai.knowledge.resetDeadLetterAction') }}
            </Button>
          </span>
        </Tooltip>
      </template>
    </template>
    <template #emptyText>
      <Empty :description="$t('pages.ai.knowledge.opsNoDeadLetters')" />
    </template>
  </Table>
</template>
