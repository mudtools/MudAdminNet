<script setup lang="ts">
import type { Recordable } from '@/types';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { h, onMounted, ref, useTemplateRef } from 'vue';

import {
  eventWaitDetail,
  eventWaitList,
  eventWaitRevive,
  eventWaitScanTimers,
  eventWaitSummary,
  eventWaitTrigger,
} from '@/api/workflow/eventWait';
import { Page, useVbenModal } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { dateCell, formatDateTime } from '@mud/foundation';
import {
  Descriptions,
  DescriptionsItem,
  Modal,
  Select,
  Space,
  Spin,
  Tag,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import messageModal from './message-modal.vue';

defineOptions({ name: 'WorkflowEventWait' });

const [MessageModal, messageModalApi] = useVbenModal({
  connectedComponent: messageModal,
});

function handleMessage() {
  messageModalApi.setData({});
  messageModalApi.open();
}

/** 状态 → 展示名与色板（与后端 WorkflowEventNames.StatusName 口径一致） */
const STATUS_META: Record<string, { color: string; text: string }> = {
  WAITING: { color: 'processing', text: '待触发' },
  RUNNING: { color: 'blue', text: '执行中' },
  RETRY: { color: 'warning', text: '重试中' },
  DEAD: { color: 'error', text: '已死' },
  CANCELLED: { color: 'default', text: '已取消' },
};

const STAT_KEYS = [
  { key: 'WAITING', label: '待触发', color: 'text-primary' },
  { key: 'RUNNING', label: '执行中', color: 'text-primary' },
  { key: 'RETRY', label: '重试中', color: 'text-orange-500' },
  { key: 'DEAD', label: '已死', color: 'text-red-500' },
] as const;

const EVENT_TYPE_OPTIONS = [
  { label: '定时启动', value: 'TIMER_START' },
  { label: '定时捕获', value: 'TIMER_CATCH' },
  { label: '定时边界', value: 'TIMER_BOUNDARY' },
  { label: '消息启动', value: 'MESSAGE_START' },
  { label: '消息捕获', value: 'MESSAGE_CATCH' },
  { label: '消息边界', value: 'MESSAGE_BOUNDARY' },
];

const STATUS_OPTIONS = Object.entries(STATUS_META).map(([value, meta]) => ({
  label: meta.text,
  value,
}));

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

const columns: VxeGridProps['columns'] = [
  {
    field: 'eventTypeName',
    minWidth: 120,
    slots: {
      default: ({ row }) => row.eventTypeName ?? row.eventType,
    },
    title: '事件类型',
  },
  { field: 'eventName', minWidth: 140, title: '事件名称' },
  {
    field: 'status',
    minWidth: 100,
    slots: {
      default: ({ row }: Recordable<any>) => {
        const meta = STATUS_META[row.status as string];
        return meta
          ? h(Tag, { color: meta.color }, () => meta.text)
          : (row.status as string);
      },
    },
    title: '状态',
  },
  {
    field: 'nextTriggerAt',
    minWidth: 170,
    title: '下次触发',
    formatter: dateCell,
  },
  {
    field: 'retryCount',
    minWidth: 120,
    slots: {
      default: ({ row }) => `${row.retryCount ?? 0}/${row.maxRetryCount ?? 0}`,
    },
    title: '重试',
  },
  { field: 'nodeCode', minWidth: 120, title: '事件节点' },
  { field: 'flowName', minWidth: 140, title: '流程' },
  {
    field: 'lastError',
    minWidth: 220,
    showOverflow: 'tooltip',
    title: '最后错误',
  },
  {
    field: 'action',
    fixed: 'right',
    slots: { default: 'action' },
    title: '操作',
    width: 170,
  },
];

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
    title: '手动触发',
    content: `确认按等待记录手动补发一次「${row.flowName ?? row.nodeCode ?? row.id}」？补发不会推进下次触发时间。`,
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
    title: '提示',
    content: '确认复活该等待记录？将按触发策略从当前时间重新排期。',
    centered: true,
    onOk: async () => {
      await eventWaitRevive(row.id);
      await refreshAll();
    },
  });
}

async function handleScan() {
  const count = await eventWaitScanTimers();
  window.message.success(`本次扫描触发 ${count} 条定时事件`);
  await refreshAll();
}

const detailOpen = ref(false);
const detail = ref<Recordable<any>>({});

async function handleDetail(row: Recordable<any>) {
  detail.value = await eventWaitDetail(row.id);
  detailOpen.value = true;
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
                placeholder="等待状态"
                @change="handleFilterChange"
              />
              <Select
                v-model:value="eventTypeFilter"
                :max-tag-count="1"
                :options="EVENT_TYPE_OPTIONS"
                allow-clear
                class="w-[190px]"
                mode="multiple"
                placeholder="事件类型"
                @change="handleFilterChange"
              />
            </Space>
          </template>
          <template #toolbar-right>
            <Space>
              <a-button
                v-access:code="['workflow:event:message']"
                @click="handleMessage"
              >
                投递消息
              </a-button>
              <a-button
                v-access:code="['workflow:eventWait:list']"
                @click="reload"
              >
                <ReloadOutlined />
                刷新
              </a-button>
              <a-button
                v-access:code="['workflow:event:scan']"
                @click="handleScan"
              >
                立即扫描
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
                手动触发
              </a-button>
              <a-button
                v-if="canRevive(row)"
                v-access:code="['workflow:eventWait:trigger']"
                size="small"
                type="link"
                @click.stop="handleRevive(row)"
              >
                复活
              </a-button>
              <a-button
                v-access:code="['workflow:eventWait:query']"
                size="small"
                type="link"
                @click.stop="handleDetail(row)"
              >
                详情
              </a-button>
            </div>
          </template>
          <template #loading>
            <Spin :spinning="tableLoading" size="large" />
          </template>
        </VxeGrid>
      </div>
    </div>

    <Modal
      v-model:open="detailOpen"
      :footer="null"
      title="事件等待详情"
      width="720px"
    >
      <Descriptions :column="2" bordered size="small">
        <DescriptionsItem label="记录ID">{{ detail.id }}</DescriptionsItem>
        <DescriptionsItem label="状态">
          {{ STATUS_META[detail.status as string]?.text ?? detail.status }}
        </DescriptionsItem>
        <DescriptionsItem label="事件类型">
          {{ detail.eventTypeName ?? detail.eventType }}
        </DescriptionsItem>
        <DescriptionsItem label="事件名称">{{
          detail.eventName
        }}</DescriptionsItem>
        <DescriptionsItem label="流程">{{ detail.flowName }}</DescriptionsItem>
        <DescriptionsItem label="事件节点">{{
          detail.nodeCode
        }}</DescriptionsItem>
        <DescriptionsItem label="关联实例">{{
          detail.instanceId
        }}</DescriptionsItem>
        <DescriptionsItem label="业务主键">{{
          detail.businessId
        }}</DescriptionsItem>
        <DescriptionsItem label="触发策略">
          {{ detail.triggerType }} / {{ detail.triggerInterval }}
        </DescriptionsItem>
        <DescriptionsItem label="下次触发">{{
          formatDateTime(detail.nextTriggerAt) || '-'
        }}</DescriptionsItem>
        <DescriptionsItem label="重试次数">
          {{ detail.retryCount ?? 0 }}/{{ detail.maxRetryCount ?? 0 }}
        </DescriptionsItem>
        <DescriptionsItem label="触发次数">
          {{ detail.repeatCount ?? 0 }}/{{ detail.maxRepeatCount ?? 0 }}
        </DescriptionsItem>
        <DescriptionsItem :span="2" label="载荷">
          <pre class="break-all whitespace-pre-wrap">{{ detail.payload }}</pre>
        </DescriptionsItem>
        <DescriptionsItem :span="2" label="最后错误">
          <pre class="break-all whitespace-pre-wrap">{{
            detail.lastError
          }}</pre>
        </DescriptionsItem>
      </Descriptions>
    </Modal>
    <MessageModal @reload="refreshAll" />
  </Page>
</template>
