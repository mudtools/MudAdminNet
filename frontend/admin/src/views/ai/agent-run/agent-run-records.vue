<script setup lang="ts">
import type { AiAgentRunListItem } from '@mud/contracts/ai';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, onMounted, ref, useTemplateRef, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  aiAgentRunCancel,
  aiAgentRunInfo,
  aiAgentRunPage,
  aiAgentRunRedeliver,
  aiAgentRunRemove,
  aiAgentRunRetry,
} from '@/api/ai/agent-run';
import { useVbenModal } from '@/components';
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
import { Button, Space, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import AgentRunDetailModal from './agent-run-detail-modal.vue';
import AgentRunSearch from './agent-run-search.vue';
import { columns } from './data';

const props = withDefaults(
  defineProps<{
    /** 从任务列表下钻预筛的运行任务主键（字符串雪花 ID） */
    jobId?: string;
    /** 预筛任务名称，仅用于预筛标签展示 */
    jobName?: string;
  }>(),
  { jobId: undefined, jobName: undefined },
);

const emit = defineEmits<{
  changeFilter: [jobId: string];
  clearFilter: [];
}>();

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
        // 任务 ID 为字符串雪花 ID，空串视为未筛选，避免长整型绑定失败
        const jobId = String(values.jobId ?? '').trim();
        if (jobId) {
          values.jobId = jobId;
        } else {
          delete values.jobId;
        }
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

const route = useRoute();
const router = useRouter();

/** 预筛任务变化（下钻 / 清除）时同步搜索表单并重新查询 */
watch(
  () => props.jobId,
  async (jobId) => {
    searchFormRef.value?.setValues({ jobId: jobId ?? undefined });
    if (jobId) {
      await reload({ jobId });
    } else {
      await reload();
    }
  },
);

function handleSubmit(values: Record<string, any>) {
  const jobId = String(values.jobId ?? '').trim();
  if (props.jobId) {
    if (!jobId) {
      emit('clearFilter');
      return;
    }
    if (jobId !== props.jobId) {
      emit('changeFilter', jobId);
      return;
    }
  }
  void reload(values);
}

function handleReset() {
  if (props.jobId) {
    emit('clearFilter');
    return;
  }
  void reload();
}

/** 投递消息携带 ?id= 直达详情：进入列表页即按主键打开详情弹窗 */
onMounted(async () => {
  if (props.jobId) {
    searchFormRef.value?.setValues({ jobId: props.jobId });
    await reload({ jobId: props.jobId });
  }
  const id = route.query.id;
  if (!id) {
    return;
  }
  const details = await aiAgentRunInfo(String(id));
  detailModalApi.setData(details);
  detailModalApi.open();
  // 处理完直达参数后清掉 id，避免刷新或返回时重复弹出详情
  await router.replace({ query: { ...route.query, id: undefined } });
});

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
  <div class="flex h-full min-h-0 flex-col gap-3">
    <Spin
      :delay="300"
      size="large"
      :spinning="tableLoading"
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
    >
      <div class="flex h-full min-h-0 flex-col gap-3">
        <AgentRunSearch
          ref="searchFormRef"
          @reset="handleReset"
          @submit="handleSubmit"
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
              <div class="flex min-w-0 flex-wrap items-center gap-2">
                <div class="text-[16px] font-medium">
                  {{ $t('pages.ai.agentRun.listTitle') }}
                </div>
                <Tag
                  v-if="jobId"
                  closable
                  color="blue"
                  @close="emit('clearFilter')"
                >
                  {{
                    $t('pages.ai.agentRun.autoTask.runsPresetChip', {
                      name: jobName || jobId,
                    })
                  }}
                </Tag>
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
            <template #empty>
              <div class="text-muted-foreground py-10 text-center text-sm">
                {{ $t('pages.ai.agentRun.autoTask.runsEmptyHint') }}
              </div>
            </template>
            <template #action="{ row }">
              <Space>
                <action-button
                  v-access:code="['ai:agent-run:list']"
                  @click.stop="handleDetail(row)"
                >
                  {{ $t('pages.common.info') }}
                </action-button>
                <action-button
                  v-if="canRetry(row)"
                  v-access:code="['ai:agent-run:retry']"
                  @click.stop="handleRetry(row)"
                >
                  {{ $t('pages.ai.agentRun.retry') }}
                </action-button>
                <action-button
                  v-if="canRedeliver(row)"
                  v-access:code="['ai:agent-run:redeliver']"
                  @click.stop="handleRedeliver(row)"
                >
                  {{ $t('pages.ai.agentRun.redeliver') }}
                </action-button>
                <action-button
                  v-if="canCancel(row)"
                  v-access:code="['ai:agent-run:cancel']"
                  @click.stop="handleCancel(row)"
                >
                  {{ $t('pages.ai.agentRun.cancel') }}
                </action-button>
                <action-button
                  danger
                  v-access:code="['ai:agent-run:remove']"
                  :icon="h(DeleteOutlined)"
                  @click.stop="handleRemove(row)"
                >
                  {{ $t('pages.common.delete') }}
                </action-button>
              </Space>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
    <DetailModal />
  </div>
</template>
