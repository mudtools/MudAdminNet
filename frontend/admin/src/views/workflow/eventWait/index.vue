<script setup lang="ts">
import type { Recordable } from '@/types';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, onMounted, ref, useTemplateRef } from 'vue';

import {
  eventWaitList,
  eventWaitRevive,
  eventWaitScanTimers,
  eventWaitSummary,
  eventWaitTrigger,
} from '@/api/workflow/eventWait';
import { Page, useVbenModal } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { ReloadOutlined, ScanOutlined, SendOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Select, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns, STATUS_META } from './data';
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

const STAT_KEYS = computed(() => [
  {
    key: 'WAITING',
    label: t('pages.workflow.eventWait.status.waiting'),
    color: 'text-primary',
  },
  {
    key: 'RUNNING',
    label: t('pages.workflow.eventWait.status.running'),
    color: 'text-primary',
  },
  {
    key: 'RETRY',
    label: t('pages.workflow.eventWait.status.retry'),
    color: 'text-orange-500',
  },
  {
    key: 'DEAD',
    label: t('pages.workflow.eventWait.status.dead'),
    color: 'text-red-500',
  },
]);

const EVENT_TYPE_OPTIONS = computed(() => [
  {
    label: t('pages.workflow.eventWait.eventTypeOption.timerStart'),
    value: 'TIMER_START',
  },
  {
    label: t('pages.workflow.eventWait.eventTypeOption.timerCatch'),
    value: 'TIMER_CATCH',
  },
  {
    label: t('pages.workflow.eventWait.eventTypeOption.timerBoundary'),
    value: 'TIMER_BOUNDARY',
  },
  {
    label: t('pages.workflow.eventWait.eventTypeOption.messageStart'),
    value: 'MESSAGE_START',
  },
  {
    label: t('pages.workflow.eventWait.eventTypeOption.messageCatch'),
    value: 'MESSAGE_CATCH',
  },
  {
    label: t('pages.workflow.eventWait.eventTypeOption.messageBoundary'),
    value: 'MESSAGE_BOUNDARY',
  },
]);

const STATUS_OPTIONS = computed(() =>
  Object.entries(STATUS_META).map(([value, meta]) => ({
    label: t(meta.text),
    value,
  })),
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

async function loadSummary() {
  const data = await eventWaitSummary(buildQuery());
  summary.value = Object.fromEntries(
    Object.entries(data ?? {}).map(([key, value]) => [key, Number(value ?? 0)]),
  );
}

async function refreshAll() {
  await Promise.all([Promise.resolve(reload()), loadSummary()]);
}

function handleFilterChange() {
  reload();
  loadSummary();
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
      await eventWaitTrigger({ waitId: row.id });
      await refreshAll();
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
      await eventWaitRevive(row.id);
      await refreshAll();
    },
  });
}

async function handleScan() {
  const count = await eventWaitScanTimers();
  window.message.success(t('pages.workflow.eventWait.scanResult', { count }));
  await refreshAll();
}

const canRevive = (row: Recordable<any>) => row.status === 'DEAD';
/** 后端 TryStartFromWaitAsync 支持启动类事件（定时启动/消息启动）手动补发 */
const canTrigger = (row: Recordable<any>) =>
  ['MESSAGE_START', 'TIMER_START'].includes(row.eventType);

onMounted(loadSummary);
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
