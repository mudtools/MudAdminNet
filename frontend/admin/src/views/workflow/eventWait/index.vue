<script setup lang="ts">
import type { Recordable } from '@/types';
import type { VxeGridInstance } from 'vxe-table';

import {
  computed,
  h,
  onBeforeUnmount,
  onMounted,
  ref,
  useTemplateRef,
} from 'vue';

import {
  eventWaitList,
  eventWaitRevive,
  eventWaitScanTimers,
  eventWaitSummary,
  eventWaitTrigger,
} from '@/api/workflow/eventWait';
import { Page, useVbenModal } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { getDictOptions } from '@/utils/dict';
import { ReloadOutlined, ScanOutlined, SendOutlined } from '@antdv-next/icons';
import { DictEnum } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Select, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';
import EventWaitDetailModal from './event-wait-detail-modal.vue';
import messageModal from './message-modal.vue';

defineOptions({ name: 'WorkflowEventWait' });

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const [MessageModal, messageModalApi] = useVbenModal({
  connectedComponent: messageModal,
});

const [DetailModal, detailModalApi] = useVbenModal({
  connectedComponent: EventWaitDetailModal,
});

function handleMessage() {
  messageModalApi.setData({});
  messageModalApi.open();
}

function handleDetail(row: Recordable<any>) {
  detailModalApi.setData({ id: row.id });
  detailModalApi.open();
}

/** 字典 listClass → 统计卡配色 */
const STATUS_COLORS: Record<string, string> = {
  danger: 'text-red-500',
  info: 'text-primary',
  primary: 'text-primary',
  success: 'text-green-500',
  warning: 'text-orange-500',
};

const STAT_KEYS = computed(() =>
  getDictOptions(DictEnum.WF_EVENT_WAIT_STATUS).map((item) => ({
    key: String(item.value),
    label: item.label,
    color: STATUS_COLORS[item.listClass ?? ''] ?? 'text-primary',
  })),
);

const EVENT_TYPE_OPTIONS = computed(() =>
  getDictOptions(DictEnum.WF_EVENT_TYPE),
);

const STATUS_OPTIONS = computed(() =>
  getDictOptions(DictEnum.WF_EVENT_WAIT_STATUS),
);

const statusFilter = ref<string[]>([]);
const eventTypeFilter = ref<string[]>([]);
const summary = ref<Record<string, number>>({});
const tableLoading = ref(false);

function buildQuery() {
  return {
    statuses:
      statusFilter.value.length > 0 ? statusFilter.value.join(',') : undefined,
    eventTypes:
      eventTypeFilter.value.length > 0
        ? eventTypeFilter.value.join(',')
        : undefined,
    // 后端默认 timerOnly=true 只返回定时类；运维页要能看到消息类等待行（含 DEAD），
    // 故显式关闭该默认，筛选交给事件类型多选。
    timerOnly: false,
  };
}

const gridOptions = withDefaultVxeGridOptions<Recordable<any>>({
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }) => {
        tableLoading.value = true;
        try {
          return await eventWaitList({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...buildQuery(),
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  rowConfig: { keyField: 'id' },
  id: 'workflow-event-wait-index',
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
      tools: 'toolbar-right',
    },
  },
});

const tableRef = useTemplateRef<VxeGridInstance<Recordable<any>>>('tableRef');

function reload() {
  tableRef.value?.commitProxy('query');
}

let summarySeq = 0;

async function loadSummary() {
  const current = ++summarySeq;
  const query = buildQuery();
  try {
    const data = await eventWaitSummary(query);
    if (current !== summarySeq) return;
    summary.value = Object.fromEntries(
      Object.entries(data ?? {}).map(([key, value]) => [
        key.toUpperCase(),
        Number(value ?? 0),
      ]),
    );
  } catch {
    // 汇总失败保留上一次统计，不阻断列表
  }
}

async function refreshAll() {
  await Promise.all([Promise.resolve(reload()), loadSummary()]);
}

function handleFilterChange() {
  reload();
  void loadSummary();
}

/** 手动补发：直接按等待行触发一次，不推进排期（后端 advanceWait=false） */
function handleTrigger(row: Recordable<any>) {
  window.modal.confirm({
    title: t('pages.workflow.eventWait.triggerTitle'),
    content: t('pages.workflow.eventWait.triggerConfirm', {
      name: row.flowName ?? row.nodeCode ?? row.id,
    }),
    centered: true,
    onOk: async () => {
      try {
        await eventWaitTrigger({ waitId: row.id });
        await refreshAll();
      } catch {
        // 业务错误由 runtime.http 统一提示
      }
    },
  });
}

/** 复活：仅 DEAD 可复活，后端重算排期回到 WAITING */
function handleRevive(row: Recordable<any>) {
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.workflow.eventWait.reviveConfirm'),
    centered: true,
    onOk: async () => {
      try {
        await eventWaitRevive(row.id);
        await refreshAll();
      } catch {
        // 业务错误由 runtime.http 统一提示
      }
    },
  });
}

async function handleScan() {
  try {
    const count = await eventWaitScanTimers();
    window.message.success(t('pages.workflow.eventWait.scanResult', { count }));
    await refreshAll();
  } catch {
    // 业务错误由 runtime.http 统一提示
  }
}

const canRevive = (row: Recordable<any>) => row.status === 'DEAD';
/** 后端 TryStartFromWaitAsync 支持启动类事件（定时启动/消息启动）手动补发 */
const canTrigger = (row: Recordable<any>) =>
  ['MESSAGE_START', 'TIMER_START'].includes(row.eventType);

onMounted(() => {
  void loadSummary();
});

onBeforeUnmount(() => {
  summarySeq++;
});
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-3">
      <div class="grid grid-cols-2 gap-3 md:grid-cols-4">
        <div
          v-for="stat in STAT_KEYS"
          :key="stat.key"
          class="bg-card rounded-lg p-4"
        >
          <div class="text-muted-foreground text-xs">{{ stat.label }}</div>
          <div class="mt-1 text-2xl font-semibold" :class="[stat.color]">
            {{ summary[stat.key] ?? 0 }}
          </div>
        </div>
      </div>

      <div class="bg-card flex-1 overflow-hidden rounded-lg">
        <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
          <template #toolbar-left>
            <Space>
              <Select
                v-model:value="statusFilter"
                :max-tag-count="1"
                :options="STATUS_OPTIONS"
                allow-clear
                class="w-[180px]"
                mode="multiple"
                :placeholder="$t('pages.workflow.eventWait.statusPlaceholder')"
                @change="handleFilterChange"
              />
              <Select
                v-model:value="eventTypeFilter"
                :max-tag-count="1"
                :options="EVENT_TYPE_OPTIONS"
                allow-clear
                class="w-[190px]"
                mode="multiple"
                :placeholder="
                  $t('pages.workflow.eventWait.eventTypePlaceholder')
                "
                @change="handleFilterChange"
              />
            </Space>
          </template>
          <template #toolbar-right>
            <Space>
              <a-button
                v-access:code="['workflow:event:message']"
                :icon="h(SendOutlined)"
                @click="handleMessage"
              >
                {{ $t('pages.workflow.eventWait.deliverMessage') }}
              </a-button>
              <a-button
                v-access:code="['workflow:eventWait:list']"
                :icon="h(ReloadOutlined)"
                @click="reload"
              >
                {{ $t('pages.common.refresh') }}
              </a-button>
              <a-button
                v-access:code="['workflow:event:scan']"
                :icon="h(ScanOutlined)"
                @click="handleScan"
              >
                {{ $t('pages.workflow.eventWait.scan') }}
              </a-button>
            </Space>
          </template>
          <template #action="{ row }">
            <div class="flex flex-col">
              <a-button
                v-if="canTrigger(row)"
                v-access:code="['workflow:eventWait:trigger']"
                size="small"
                type="link"
                @click.stop="handleTrigger(row)"
              >
                {{ $t('pages.workflow.eventWait.trigger') }}
              </a-button>
              <a-button
                v-if="canRevive(row)"
                v-access:code="['workflow:eventWait:trigger']"
                size="small"
                type="link"
                @click.stop="handleRevive(row)"
              >
                {{ $t('pages.workflow.eventWait.revive') }}
              </a-button>
              <a-button
                v-access:code="['workflow:eventWait:query']"
                size="small"
                type="link"
                @click.stop="handleDetail(row)"
              >
                {{ $t('pages.common.info') }}
              </a-button>
            </div>
          </template>
          <template #loading>
            <Spin :spinning="tableLoading" size="large" />
          </template>
        </VxeGrid>
      </div>
    </div>

    <DetailModal />
    <MessageModal @reload="refreshAll" />
  </Page>
</template>
