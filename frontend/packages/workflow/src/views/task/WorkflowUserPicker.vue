<script setup lang="ts">
import type { TableColumnsType } from 'antdv-next';

import type { WorkflowDirectoryUser } from '../../core/index.js';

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

import { useAsyncGuard } from '../composables/async-guard.js';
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

const context = useWorkflowContext();
const keyword = ref('');
const pageNum = ref(1);
const pageSize = 10;
const rows = ref<WorkflowDirectoryUser[]>([]);
const total = ref(0);
/** 跨页选择缓存：按 userId 累积已选行，翻页不丢失 */
const pickedMap = ref<Record<string, WorkflowDirectoryUser>>({});
const selectedKeys = ref<string[]>([]);
const loading = ref(false);
const error = ref('');
const guard = useAsyncGuard();

const columns: TableColumnsType<WorkflowDirectoryUser> = [
  { dataIndex: 'userName', key: 'userName', title: '账号', width: 150 },
  { dataIndex: 'nickName', key: 'nickName', title: '姓名', width: 140 },
  { dataIndex: 'deptName', key: 'deptName', title: '部门' },
];

const allowed = computed(() => new Set(props.allowUserIds ?? []));
const selectableRows = computed(() =>
  rows.value.filter((row) => isAllowed(row.userId)),
);
const pickedUsers = computed(() => Object.values(pickedMap.value));

watch(
  () => props.open,
  (open) => {
    if (!open) return;
    guard.next();
    keyword.value = '';
    pageNum.value = 1;
    pickedMap.value = Object.fromEntries(
      (props.selected ?? [])
        .filter((row) => isAllowed(row.userId))
        .map((row) => [row.userId, row]),
    );
    selectedKeys.value = Object.keys(pickedMap.value);
    void load();
  },
  { immediate: true },
);

async function load(): Promise<void> {
  const current = guard.next();
  loading.value = true;
  error.value = '';
  try {
    const result = await context.api.directory.listUsers({
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize,
      userIds: props.allowUserIds?.join(',') || undefined,
    });
    if (!guard.isCurrent(current)) return;
    rows.value = result.rows;
    total.value = result.total;
  } catch (cause) {
    if (guard.isCurrent(current)) {
      error.value = cause instanceof Error ? cause.message : '人员列表加载失败';
    }
  } finally {
    if (guard.isCurrent(current)) loading.value = false;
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
): void {
  const keySet = new Set(keys.map(String));
  const safeRows = selectedRows.filter((row) => isAllowed(row.userId));
  if (!props.multiple) {
    pickedMap.value = Object.fromEntries(
      safeRows.slice(0, 1).map((row) => [row.userId, row]),
    );
    selectedKeys.value = Object.keys(pickedMap.value);
    return;
  }
  const next: Record<string, WorkflowDirectoryUser> = {};
  for (const key of Object.keys(pickedMap.value)) {
    const row = pickedMap.value[key];
    if (row && keySet.has(key) && isAllowed(row.userId)) {
      next[key] = row;
    }
  }
  for (const row of safeRows) {
    if (keySet.has(String(row.userId))) {
      next[row.userId] = row;
    }
  }
  pickedMap.value = next;
  selectedKeys.value = Object.keys(next);
}

function remove(userId: string): void {
  const next = { ...pickedMap.value };
  delete next[userId];
  pickedMap.value = next;
  selectedKeys.value = Object.keys(next);
}

function confirm(): void {
  emit('confirm', pickedUsers.value);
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
      <Button
        :disabled="pickedUsers.length === 0"
        type="primary"
        @click="confirm"
      >
        确定{{ pickedUsers.length > 0 ? `（${pickedUsers.length}）` : '' }}
      </Button>
    </Space>

    <Space v-if="pickedUsers.length > 0" class="mb-3" wrap>
      <Tag
        v-for="user in pickedUsers"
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
          showQuickJumper: true,
          total,
          onChange: changePage,
        }"
        :preserve-selected-row-keys="true"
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
