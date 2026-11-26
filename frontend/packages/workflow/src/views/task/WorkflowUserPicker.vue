<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import {
  Alert,
  Button,
  Input,
  Modal,
  Space,
  Spin,
  Table,
  Tag,
} from 'antdv-next';
import type { TableColumnsType } from 'antdv-next';

import type { WorkflowDirectoryUser } from '../../core/index.js';
import { useWorkflowContext } from '../context.js';

const props = defineProps<{
  allowUserIds?: string[];
  multiple?: boolean;
  open: boolean;
  selected?: WorkflowDirectoryUser[];
  title?: string;
}>();

const emit = defineEmits<{
  confirm: [users: WorkflowDirectoryUser[]];
  'update:open': [open: boolean];
}>();

const { api } = useWorkflowContext();
const keyword = ref('');
const pageNum = ref(1);
const pageSize = 10;
const rows = ref<WorkflowDirectoryUser[]>([]);
const total = ref(0);
const selected = ref<WorkflowDirectoryUser[]>([]);
const selectedKeys = ref<string[]>([]);
const loading = ref(false);
const error = ref('');
let token = 0;

const columns: TableColumnsType<WorkflowDirectoryUser> = [
  { dataIndex: 'userName', key: 'userName', title: '账号', width: 150 },
  { dataIndex: 'nickName', key: 'nickName', title: '姓名', width: 140 },
  { dataIndex: 'deptName', key: 'deptName', title: '部门' },
];

const allowed = computed(() => new Set(props.allowUserIds ?? []));
const selectableRows = computed(() =>
  rows.value.filter((row) => isAllowed(row.userId)),
);

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    token += 1;
    keyword.value = '';
    pageNum.value = 1;
    selected.value = (props.selected ?? []).filter((row) =>
      isAllowed(row.userId),
    );
    selectedKeys.value = selected.value.map((row) => row.userId);
    void load();
  },
  { immediate: true },
);

async function load(): Promise<void> {
  const current = ++token;
  loading.value = true;
  error.value = '';
  try {
    const result = await api.directory.listUsers({
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize,
      userIds: props.allowUserIds?.join(',') || undefined,
    });
    if (current !== token) return;
    rows.value = result.rows;
    total.value = result.total;
  } catch (cause) {
    if (current === token) {
      error.value = cause instanceof Error ? cause.message : '人员列表加载失败';
    }
  } finally {
    if (current === token) loading.value = false;
  }
}

function search(): void {
  pageNum.value = 1;
  void load();
}

function changePage(page: number): void {
  pageNum.value = page;
  void load();
}

function changeSelection(
  keys: (number | string)[],
  selectedRows: WorkflowDirectoryUser[],
) {
  const safeRows = selectedRows.filter((row) => isAllowed(row.userId));
  if (!props.multiple) {
    selected.value = safeRows.slice(0, 1);
    selectedKeys.value = selected.value.map((row) => row.userId);
    return;
  }
  const map = new Map(
    safeRows.map((row) => [String(row.userId), row] as const),
  );
  const keySet = new Set(keys.map(String));
  for (const [key, row] of map) {
    if (!keySet.has(key)) map.delete(key);
  }
  selected.value = [...map.values()];
  selectedKeys.value = selected.value.map((row) => row.userId);
}

function remove(userId: string): void {
  selected.value = selected.value.filter((row) => row.userId !== userId);
  selectedKeys.value = selected.value.map((row) => row.userId);
}

function confirm(): void {
  emit('confirm', selected.value);
  emit('update:open', false);
}

function isAllowed(userId: string): boolean {
  return props.allowUserIds?.length ? allowed.value.has(userId) : true;
}
</script>

<template>
  <Modal
    :footer="null"
    :open="open"
    :title="title || (multiple ? '选择人员' : '选择转办人员')"
    width="760px"
    @update:open="emit('update:open', $event)"
  >
    <Space class="mb-3 w-full" wrap>
      <Input
        v-model:value="keyword"
        allow-clear
        placeholder="搜索账号、姓名或部门"
        style="width: 260px"
        @press-enter="search"
      />
      <Button :loading="loading" @click="search">查询</Button>
      <Button :disabled="selected.length === 0" type="primary" @click="confirm">
        确定{{ selected.length > 0 ? `（${selected.length}）` : '' }}
      </Button>
    </Space>

    <Space v-if="selected.length > 0" class="mb-3" wrap>
      <Tag
        v-for="user in selected"
        :key="user.userId"
        closable
        color="blue"
        @close="remove(user.userId)"
      >
        {{ user.nickName || user.userName }}
      </Tag>
    </Space>

    <Alert v-if="error" :message="error" show-icon type="error" />
    <Spin :spinning="loading">
      <Table
        :columns="columns"
        :data-source="selectableRows"
        :pagination="{
          current: pageNum,
          pageSize,
          showSizeChanger: false,
          total,
          onChange: changePage,
        }"
        :row-key="(row) => row.userId"
        :row-selection="{
          type: multiple ? 'checkbox' : 'radio',
          selectedRowKeys: selectedKeys,
          onChange: changeSelection,
        }"
        size="small"
      />
    </Spin>
  </Modal>
</template>
