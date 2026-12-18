<script setup lang="ts">
import type { AiAgentRunListItem } from '@mud/contracts/ai';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import {
  aiAgentRunCancel,
  aiAgentRunInfo,
  aiAgentRunPage,
  aiAgentRunRedeliver,
  aiAgentRunRemove,
  aiAgentRunRetry,
} from '@/api/ai/agent-run';
import { Page, useVbenModal } from '@/components';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { dictLabel, findDictOption, getDictOptions } from '@/utils/dict';
import { confirmDeleteModal } from '@/utils/modal';
import { DeleteOutlined, ReloadOutlined } from '@antdv-next/icons';
import { DictEnum, toDayRangeParam } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Popconfirm, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AgentRunDetailModal from './agent-run-detail-modal.vue';
import AgentRunSearch from './agent-run-search.vue';
import { columns } from './data';

const { t } = useI18n() as unknown as {
  t: (key: string) => string;
};

/** 可被取消的状态：终态不可逆，与后端取消命令白名单一致 */
const CANCELLABLE_STATUSES = new Set(['Pending', 'Running']);

/** 可人工重跑的状态：仅失败或需人工处理的终态，与后端重跑命令白名单一致 */
const RETRYABLE_STATUSES = new Set(['Failed', 'NeedsAttention']);

const searchFormRef = ref<InstanceType<typeof AgentRunSearch>>();
const tableLoading = ref(false);
const tableRef =
  useTemplateRef<VxeGridInstance<AiAgentRunListItem>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiAgentRunListItem>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        // 日期区间统一转为半开 [beginUtc, endExclusiveUtc)，与既有查询口径一致
        const range = toDayRangeParam(values.runDate);
        delete values.runDate;
        tableLoading.value = true;
        try {
          return await aiAgentRunPage({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
            beginUtc: range.beginTime,
            endExclusiveUtc: range.endTime,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'ai-agent-run-index',
});

const { reload } = useTableQuery(searchFormRef, tableRef);

const gridEvents: VxeGridListeners = {};

const [DetailModal, detailModalApi] = useVbenModal({
  connectedComponent: AgentRunDetailModal,
});

/** 状态/身份/投递文案与配色统一取字典，缺项回退状态码，避免脏数据渲染成空白 */
const statusOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_STATUS),
);
const identityOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_IDENTITY),
);
const deliveryOptions = computed(() =>
  getDictOptions(DictEnum.AI_AGENT_RUN_DELIVERY),
);

function statusText(status: string) {
  return dictLabel(statusOptions.value, status);
}

function statusColor(status: string) {
  return findDictOption(statusOptions.value, status)?.listClass ?? 'default';
}

function identityText(identity: string) {
  return dictLabel(identityOptions.value, identity);
}

function deliveryText(status: string) {
  return dictLabel(deliveryOptions.value, status);
}

function canCancel(row: AiAgentRunListItem) {
  return CANCELLABLE_STATUSES.has(row.status);
}

function canRetry(row: AiAgentRunListItem) {
  return RETRYABLE_STATUSES.has(row.status);
}

function canRedeliver(row: AiAgentRunListItem) {
  return row.deliveryStatus === 'Failed';
}

async function handleDetail(row: AiAgentRunListItem) {
  const details = await aiAgentRunInfo(row.id);
  detailModalApi.setData(details);
  detailModalApi.open();
}

function handleRetry(row: AiAgentRunListItem) {
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.ai.agentRun.retryConfirm'),
    onOk: async () => {
      await aiAgentRunRetry(row.id);
      await reload();
    },
  });
}

function handleRedeliver(row: AiAgentRunListItem) {
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.ai.agentRun.redeliverConfirm'),
    onOk: async () => {
      await aiAgentRunRedeliver(row.id);
      await reload();
    },
  });
}

function handleCancel(row: AiAgentRunListItem) {
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.ai.agentRun.cancelConfirm'),
    onOk: async () => {
      await aiAgentRunCancel(row.id);
      await reload();
    },
  });
}

function handleRemove(row: AiAgentRunListItem) {
  confirmDeleteModal({
    onValidated: async () => {
      await aiAgentRunRemove(row.id);
      await reload();
    },
  });
}
</script>

<template>
  <Page auto-content-height>
    <Spin
      :delay="300"
      size="large"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full flex-col gap-3">
        <AgentRunSearch
          ref="searchFormRef"
          @reset="reload"
          @submit="(values) => reload(values)"
        >
          <template #toolbar>
            <Button
              v-access:code="['ai:agent-run:list']"
              :icon="h(ReloadOutlined)"
              @click="reload()"
            >
              {{ $t('pages.common.refresh') }}
            </Button>
          </template>
        </AgentRunSearch>
        <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg">
          <VxeGrid
            ref="tableRef"
            v-bind="gridOptions"
            v-on="gridEvents"
            class="pt-0 pb-2"
          >
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.agentRun.listTitle') }}
              </div>
            </template>
            <template #status="{ row }">
              <Tag :color="statusColor(row.status)">
                {{ statusText(row.status) }}
              </Tag>
            </template>
            <template #identity="{ row }">
              {{ identityText(row.runIdentity) }}
            </template>
            <template #turns="{ row }">
              {{ row.usedTurns }} / {{ row.maxTurns }}
            </template>
            <template #tokens="{ row }">
              {{
                row.budgetTokens > 0
                  ? `${row.usedTokens} / ${row.budgetTokens}`
                  : `${row.usedTokens} / ${$t('pages.ai.agentRun.unlimited')}`
              }}
            </template>
            <template #delivery="{ row }">
              {{ deliveryText(row.deliveryStatus) }}
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['ai:agent-run:list']"
                  @click.stop="handleDetail(row)"
                >
                  {{ $t('pages.common.info') }}
                </action-button>
                <Popconfirm
                  v-if="canRetry(row)"
                  placement="left"
                  :title="$t('pages.ai.agentRun.retryConfirm')"
                  @confirm="handleRetry(row)"
                >
                  <action-button
                    v-access:code="['ai:agent-run:retry']"
                    @click.stop=""
                  >
                    {{ $t('pages.ai.agentRun.retry') }}
                  </action-button>
                </Popconfirm>
                <Popconfirm
                  v-if="canRedeliver(row)"
                  placement="left"
                  :title="$t('pages.ai.agentRun.redeliverConfirm')"
                  @confirm="handleRedeliver(row)"
                >
                  <action-button
                    v-access:code="['ai:agent-run:redeliver']"
                    @click.stop=""
                  >
                    {{ $t('pages.ai.agentRun.redeliver') }}
                  </action-button>
                </Popconfirm>
                <Popconfirm
                  v-if="canCancel(row)"
                  placement="left"
                  :title="$t('pages.ai.agentRun.cancelConfirm')"
                  @confirm="handleCancel(row)"
                >
                  <action-button
                    v-access:code="['ai:agent-run:cancel']"
                    @click.stop=""
                  >
                    {{ $t('pages.ai.agentRun.cancel') }}
                  </action-button>
                </Popconfirm>
                <Popconfirm
                  placement="left"
                  :title="$t('pages.common.deleteConfirm')"
                  @confirm="handleRemove(row)"
                >
                  <action-button
                    danger
                    v-access:code="['ai:agent-run:remove']"
                    :icon="h(DeleteOutlined)"
                    @click.stop=""
                  >
                    {{ $t('pages.common.delete') }}
                  </action-button>
                </Popconfirm>
              </Space>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <DetailModal />
  </Page>
</template>
