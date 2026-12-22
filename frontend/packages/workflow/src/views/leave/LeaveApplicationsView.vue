<script setup lang="ts">
import type { TableColumnsType } from 'antdv-next';

import type { LeaveVO } from '../../core/index.js';

import { onScopeDispose, reactive, ref } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { DataTable } from '@mud/ui/business/data-table';
import { Alert, Button, DatePicker, Input, Modal, Space } from 'antdv-next';

import { getLeaveTypeLabel, normalizeCalendarDate } from '../../core/index.js';
import { useWorkflowContext } from '../context.js';
import LeaveStartView from './LeaveStartView.vue';

const { api, hasAccess } = useWorkflowContext();
const rows = ref<LeaveVO[]>([]);
const total = ref(0);
const loading = ref(false);
const error = ref('');
const pageNum = ref(1);
const pageSize = 10;
const filters = reactive({
  applyCode: '',
  leaveType: undefined as string | undefined,
});
const draft = reactive({
  applyCode: '',
  leaveType: undefined as string | undefined,
});
const modalOpen = ref(false);
const editing = ref<LeaveVO>();
let token = 0;
let disposed = false;

const canCreate = hasAccess(['workflow:leave:add']);
const canEdit = hasAccess(['workflow:leave:edit']);
const columns: TableColumnsType<LeaveVO> = [
  { dataIndex: 'applyCode', key: 'applyCode', title: '申请编号' },
  { dataIndex: 'leaveType', key: 'leaveType', title: '请假类型' },
  { key: 'range', title: '请假日期' },
  { dataIndex: 'leaveDays', key: 'leaveDays', title: '天数', width: 90 },
  { dataIndex: 'status', key: 'status', title: '状态', width: 100 },
  {
    dataIndex: 'createTime',
    key: 'createTime',
    title: '创建时间',
    render: (value: string) => formatDateTime(value) || '-',
  },
  { key: 'actions', title: '操作', width: 100 },
];

async function reload(): Promise<void> {
  if (!api.leave) {
    error.value = '组合根未注入请假 API resolver';
    return;
  }
  const current = ++token;
  loading.value = true;
  error.value = '';
  try {
    const result = await api.leave.list({
      ...filters,
      pageNum: pageNum.value,
      pageSize,
    });
    if (disposed || current !== token) return;
    rows.value = result.rows;
    total.value = result.total;
  } catch (cause) {
    if (!disposed && current === token) {
      error.value = cause instanceof Error ? cause.message : '请假列表加载失败';
    }
  } finally {
    if (!disposed && current === token) loading.value = false;
  }
}

function search(): void {
  Object.assign(filters, draft);
  pageNum.value = 1;
  void reload();
}

function reset(): void {
  Object.assign(draft, { applyCode: '', leaveType: undefined });
  search();
}

function openCreate(): void {
  editing.value = undefined;
  modalOpen.value = true;
}

function openEdit(row: LeaveVO): void {
  editing.value = row;
  modalOpen.value = true;
}

function closeAndReload(): void {
  modalOpen.value = false;
  void reload();
}

function changePage(page: number): void {
  pageNum.value = page;
  void reload();
}

onScopeDispose(() => {
  disposed = true;
  token += 1;
});

void reload();
</script>

<template>
  <div class="space-y-3">
    <Alert v-if="error" :message="error" show-icon type="error" />
    <!-- 默认查询区（移动端/未注入外壳时使用）；PC 端可由应用传入 SearchForm 覆盖 -->
    <slot
      name="filters"
      :can-create="canCreate"
      :draft="draft"
      :open-create="openCreate"
      :reset="reset"
      :search="search"
    >
      <div class="flex flex-wrap items-end gap-2">
        <label
          class="flex flex-col gap-1 text-xs text-[var(--ant-color-text-secondary)]"
        >
          申请编号
          <Input
            v-model:value="draft.applyCode"
            allow-clear
            placeholder="申请编号"
            @press-enter="search"
          />
        </label>
        <label
          class="flex flex-col gap-1 text-xs text-[var(--ant-color-text-secondary)]"
        >
          发起日期
          <DatePicker v-model:value="draft.leaveType" disabled />
        </label>
        <Space>
          <Button type="primary" @click="search">查询</Button>
          <Button @click="reset">重置</Button>
          <Button v-if="canCreate" type="primary" @click="openCreate"
            >发起请假</Button
          >
        </Space>
      </div>
    </slot>

    <DataTable
      :auto-height="false"
      :columns="columns"
      :data-source="rows"
      empty-text="暂无请假申请"
      :loading="loading"
      :pagination="{ current: pageNum, pageSize, total, onChange: changePage }"
      :row-key="(row) => row.id"
    >
      <template #bodyCell="{ column, record }">
        <template v-if="column.key === 'leaveType'">
          {{ getLeaveTypeLabel(record.leaveType) }}
        </template>
        <template v-else-if="column.key === 'range'">
          {{ normalizeCalendarDate(record.startDate) }} 至
          {{ normalizeCalendarDate(record.endDate) }}
        </template>
        <Button
          v-else-if="column.key === 'actions' && canEdit"
          size="small"
          type="link"
          @click="openEdit(record)"
        >
          编辑
        </Button>
      </template>
    </DataTable>

    <Modal
      v-model:open="modalOpen"
      :title="editing ? '编辑请假申请' : '发起请假申请'"
      width="820px"
      @ok="closeAndReload"
    >
      <LeaveStartView
        v-if="modalOpen"
        :key="editing?.id || 'new'"
        :initial-value="editing"
        :leave-id="editing?.id"
        @completed="closeAndReload"
        @draft="closeAndReload"
      />
    </Modal>
  </div>
</template>
