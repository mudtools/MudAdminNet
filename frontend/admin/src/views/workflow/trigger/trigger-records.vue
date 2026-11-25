<script setup lang="ts">
import type { FlowTriggerRecord } from '@/api/workflow/trigger/model';
import type { TableProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { flowTriggerRecords } from '@/api/workflow/trigger';
import { useVbenModal } from '@/components';
import { DictEnum } from '@/constants';
import { formatDateTime } from '@/utils';
import { renderDict } from '@/utils/render';
import { Select, Table } from 'antdv-next';

const statusOptions = [
  { label: '全部状态', value: '' },
  { label: '等待发起', value: 'PENDING' },
  { label: '发起成功', value: 'SUCCESS' },
  { label: '已忽略', value: 'IGNORED' },
  { label: '发起失败', value: 'FAILED' },
];

const triggerId = ref<null | string>(null);
const triggerName = ref('');
const rows = ref<FlowTriggerRecord[]>([]);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);
const status = ref('');
const loading = ref(false);
let loadRequestSeq = 0;

const columns: TableProps['columns'] = [
  {
    title: '时间',
    dataIndex: 'createTime',
    width: 180,
    render: (value) => (value ? formatDateTime(value) : '-'),
  },
  {
    title: '状态',
    dataIndex: 'status',
    width: 110,
    render: (value) =>
      renderDict(String(value ?? ''), DictEnum.WF_TRIGGER_RECORD_STATUS),
  },
  { title: '幂等键', dataIndex: 'dedupeKey', width: 220, ellipsis: true },
  {
    title: '实例',
    dataIndex: 'instanceId',
    width: 180,
    render: (value) => value || '-',
  },
  {
    title: '重试',
    dataIndex: 'retryCount',
    width: 70,
    align: 'center',
  },
  { title: '错误摘要', dataIndex: 'error', ellipsis: true },
  {
    title: '负载',
    dataIndex: 'payload',
    ellipsis: true,
    render: (value) => (value ? String(value).slice(0, 120) : '-'),
  },
];

const pagination = computed(() => ({
  current: pageNum.value,
  pageSize: pageSize.value,
  showSizeChanger: true,
  showTotal: (value: number) => `共 ${value} 条`,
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
  <BasicModal :title="`触发记录 - ${triggerName}`" width="1080">
    <div class="mb-3 flex items-center gap-2">
      <span class="text-sm">状态</span>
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
