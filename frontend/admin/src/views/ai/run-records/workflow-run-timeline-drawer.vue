<script setup lang="ts">
import type {
  AiExecutionEventRow,
  AiWorkflowRunOpsItem,
} from '@mud/contracts/ai';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiOrchestrationRunTimeline } from '@/api/ai/orchestration';
import { useVbenDrawer } from '@/components';
import { dictLabel, getDictOptions } from '@/utils/dict';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';
import { Descriptions, Empty, Spin, Table } from 'antdv-next';

interface DrawerData {
  run?: AiWorkflowRunOpsItem;
}

const { t } = useMudI18n();
const loading = ref(false);
const run = ref<AiWorkflowRunOpsItem>();
const events = ref<AiExecutionEventRow[]>([]);

const items = computed<DescriptionsProps['items']>(() => {
  const current = run.value;
  if (!current) {
    return [];
  }
  const sourceLabel = dictLabel(
    getDictOptions(DictEnum.AI_WORKFLOW_RUN_SOURCE),
    current.source,
  );
  const statusLabel = dictLabel(
    getDictOptions(DictEnum.AI_WORKFLOW_RUN_STATUS),
    current.status,
  );
  const assoc =
    current.jobId != null ? String(current.jobId) : (current.sessionId ?? '—');
  const error = [current.errorCode, current.errorMessage]
    .filter(Boolean)
    .join(' ');
  return [
    {
      label: t('pages.ai.runRecords.workflow.detailRunKey'),
      value: current.runKey,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailSource'),
      value: sourceLabel,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailStatus'),
      value: statusLabel,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailMode'),
      value: current.orchestrationMode,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailAgent'),
      value: `${current.agentId} / v${current.agentVersionId}`,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailNodes'),
      value: `${current.usedNodes} / ${current.budgetNodes}`,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailTokens'),
      value: `${current.usedTokens} / ${current.budgetTokens}`,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailAssoc'),
      value: assoc,
    },
    {
      label: t('pages.ai.runRecords.workflow.detailError'),
      value: error || '—',
    },
    {
      label: t('pages.ai.runRecords.columnStartedAt'),
      value: formatDateTime(current.startedAt ?? undefined),
    },
    {
      label: t('pages.ai.runRecords.columnFinishedAt'),
      value: formatDateTime(current.finishedAt ?? undefined),
    },
    {
      label: t('pages.ai.runRecords.columnCreateTime'),
      value: formatDateTime(current.createTime ?? undefined),
    },
  ];
});

const columns = computed<TableProps<AiExecutionEventRow>['columns']>(() => [
  {
    dataIndex: 'seq',
    title: t('pages.ai.runRecords.workflow.timelineSeq'),
    width: 70,
  },
  {
    dataIndex: 'eventType',
    title: t('pages.ai.runRecords.workflow.timelineEvent'),
    width: 160,
  },
  {
    dataIndex: 'nodeId',
    title: t('pages.ai.runRecords.workflow.timelineNode'),
    width: 140,
  },
  {
    dataIndex: 'createdAt',
    title: t('pages.ai.runRecords.workflow.timelineTime'),
    width: 170,
  },
  {
    dataIndex: 'payloadJson',
    title: t('pages.ai.runRecords.workflow.timelinePayload'),
  },
]);

const [BasicDrawer, drawerApi] = useVbenDrawer({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = drawerApi.getData() as DrawerData;
    run.value = data?.run;
    events.value = [];
    if (!data?.run) {
      return null;
    }
    loading.value = true;
    try {
      events.value = (await aiOrchestrationRunTimeline(data.run.runId)) ?? [];
    } catch (error) {
      console.error(error);
      events.value = [];
    } finally {
      loading.value = false;
    }
    return null;
  },
});
</script>

<template>
  <BasicDrawer
    :title="$t('pages.ai.runRecords.workflow.timelineTitle')"
    :width="1000"
  >
    <Spin :spinning="loading" size="large">
      <div v-if="run" class="flex flex-col gap-4">
        <Descriptions :column="2" :items="items" bordered size="small" />
        <div>
          <div class="mb-2 text-[15px] font-medium">
            {{ $t('pages.ai.runRecords.workflow.timelineTitle') }}
          </div>
          <Empty
            v-if="!loading && events.length === 0"
            :description="$t('pages.ai.runRecords.workflow.timelineEmpty')"
          />
          <Table
            v-else
            :columns="columns"
            :data-source="events"
            :pagination="false"
            :scroll="{ x: 900 }"
            row-key="eventId"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.dataIndex === 'createdAt'">
                {{ formatDateTime(record.createdAt) }}
              </template>
              <template v-else-if="column.dataIndex === 'payloadJson'">
                <code class="text-xs break-all whitespace-pre-wrap">
                  {{ record.payloadJson }}
                </code>
              </template>
            </template>
          </Table>
        </div>
      </div>
      <Empty
        v-if="!run"
        :description="$t('pages.ai.runRecords.workflow.timelineEmpty')"
      />
    </Spin>
  </BasicDrawer>
</template>
