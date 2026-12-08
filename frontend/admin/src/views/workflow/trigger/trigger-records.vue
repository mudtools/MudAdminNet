<script setup lang="ts">
import type { FlowTriggerRecord } from '@/api/workflow/trigger/model';
import type { TableProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { flowTriggerRecords } from '@/api/workflow/trigger';
import { useVbenModal } from '@/components';
import { renderDict } from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Select, Table } from 'antdv-next';

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const statusOptions = computed(() => [
  { label: t('pages.workflow.trigger.statusAll'), value: '' },
  { label: t('pages.workflow.trigger.statusPending'), value: 'PENDING' },
  { label: t('pages.workflow.trigger.statusSuccess'), value: 'SUCCESS' },
  { label: t('pages.workflow.trigger.statusIgnored'), value: 'IGNORED' },
  { label: t('pages.workflow.trigger.statusFailed'), value: 'FAILED' },
]);

const triggerId = ref<null | string>(null);
const triggerName = ref('');
const rows = ref<FlowTriggerRecord[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);
const status = ref('');
const loading = ref(false);
let loadRequestSeq = 0;

const columns = computed<TableProps['columns']>(() => [
  {
    title: t('pages.workflow.trigger.recordTime'),
    dataIndex: 'createTime',
    width: 180,
    render: (value) => (value ? formatDateTime(value) : '-'),
  },
  {
    title: t('pages.common.status'),
    dataIndex: 'status',
    width: 110,
    render: (value) =>
      renderDict(String(value ?? ''), DictEnum.WF_TRIGGER_RECORD_STATUS),
  },
  {
    title: t('pages.workflow.trigger.recordDedupeKey'),
    dataIndex: 'dedupeKey',
    width: 220,
    ellipsis: true,
  },
  {
    title: t('pages.workflow.trigger.recordInstance'),
    dataIndex: 'instanceId',
    width: 180,
    render: (value) => value || '-',
  },
  {
    title: t('pages.workflow.trigger.recordRetry'),
    dataIndex: 'retryCount',
    width: 70,
    align: 'center',
  },
  {
    title: t('pages.workflow.trigger.recordError'),
    dataIndex: 'error',
    ellipsis: true,
  },
  {
    title: t('pages.workflow.trigger.recordPayload'),
    dataIndex: 'payload',
    ellipsis: true,
    render: (value) => (value ? String(value).slice(0, 120) : '-'),
  },
]);

const pagination = computed(() => ({
  current: pageNum.value,
  pageSize: pageSize.value,
  showSizeChanger: true,
  showQuickJumper: true,
  showTotal: (value: number) =>
    t('pages.workflow.trigger.total', { total: value }),
  total: total.value,
}));

async function load() {
  const current = ++loadRequestSeq;
  const id = triggerId.value;
  rows.value = [];
  total.value = 0;
  if (!id) {
    loading.value = false;
    return;
  }
  loading.value = true;
  try {
    const result = await flowTriggerRecords(id, {
      pageNum: pageNum.value,
      pageSize: pageSize.value,
      status: status.value || undefined,
    });
    if (current === loadRequestSeq) {
      rows.value = result.rows ?? [];
      total.value = result.total ?? 0;
    }
  } finally {
    if (current === loadRequestSeq) {
      loading.value = false;
    }
  }
}

function handleTableChange(page: { current?: number; pageSize?: number }) {
  pageNum.value = page.current ?? 1;
  pageSize.value = page.pageSize ?? 10;
  void load();
}

function handleStatusChange() {
  pageNum.value = 1;
  void load();
}

const [BasicModal, modalApi] = useVbenModal({
  footer: false,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      ++loadRequestSeq;
      loading.value = false;
      return null;
    }
    ++loadRequestSeq;
    const data = modalApi.getData() as { id: string; name?: string };
    triggerId.value = data.id;
    triggerName.value = data.name ?? '';
    pageNum.value = 1;
    status.value = '';
    await load();
  },
  onClosed() {
    ++loadRequestSeq;
    loading.value = false;
    rows.value = [];
    total.value = 0;
    triggerId.value = null;
  },
});
</script>

<template>
  <BasicModal
    :title="$t('pages.workflow.trigger.recordsTitle', { name: triggerName })"
    width="1080"
  >
    <div class="mb-3 flex items-center gap-2">
      <span class="text-sm">{{ $t('pages.common.status') }}</span>
      <Select
        class="w-40"
        :options="statusOptions"
        v-model:value="status"
        @change="handleStatusChange"
      />
    </div>
    <Table
      :columns="columns"
      :data-source="rows"
      :loading="loading"
      :pagination="pagination"
      :scroll="{ x: 'max-content' }"
      row-key="id"
      size="small"
      @change="handleTableChange"
    />
  </BasicModal>
</template>
