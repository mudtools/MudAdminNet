<script setup lang="ts">
import type { TableProps } from 'antdv-next';

import type { HandlerAuthVo, TreeVo } from '@/api/workflow/designer/model';

import { computed, ref } from 'vue';

import { useVbenModal } from '@/components';
import { handlerResult, handlerType } from '@/api/workflow/designer';
import { formatDateTime } from '@/utils';
import { Button, Input, Table, TabPane, Tabs, Tag, Tree } from 'antdv-next';

defineOptions({ name: 'HandlerSelectModal' });

const emit = defineEmits<{
  /** 选择完成：回传已选办理人行（storageId + handlerName） */
  finish: [HandlerAuthVo[]];
}>();

const [BasicModal, modalApi] = useVbenModal({
  title: '选择办理人',
  width: 1060,
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onOpened: handleOpened,
});

/** 办理人类型页签（后端 handler-type 下发） */
const tabsList = ref<string[]>([]);
const tabsValue = ref('');

const handlerCode = ref('');
const handlerName = ref('');
const groupId = ref<string | undefined>();

const tableList = ref<HandlerAuthVo[]>([]);
const treeData = ref<TreeVo[]>([]);
const loading = ref(false);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);

/** 已选办理人（跨页保留，storageId 唯一） */
const selectedMap = ref<Map<string, HandlerAuthVo>>(new Map());
const selectedRowKeys = computed(() => [...selectedMap.value.keys()]);
const selectedRows = computed(() => [...selectedMap.value.values()]);

const columns: TableProps['columns'] = [
  { title: '权限名称', dataIndex: 'handlerName', ellipsis: true },
  { title: '权限编码', dataIndex: 'handlerCode', ellipsis: true },
  { title: '入库主键', dataIndex: 'storageId', width: 180, ellipsis: true },
  { title: '权限分组', dataIndex: 'groupName', width: 140, ellipsis: true },
  {
    title: '创建时间',
    dataIndex: 'createTime',
    width: 170,
    render: (value) => formatDateTime(value) || '-',
  },
];

const rowSelection = computed<TableProps['rowSelection']>(() => ({
  type: 'checkbox',
  selectedRowKeys: selectedRowKeys.value,
  preserveSelectedRowKeys: true,
  onChange: handleSelectionChange,
}));

const treeFieldNames = { key: 'id', title: 'name', children: 'children' };

async function handleOpened() {
  const { selected = [] } = (modalApi.getData() ?? {}) as {
    selected?: HandlerAuthVo[];
  };
  selectedMap.value = new Map(
    selected.filter((row) => row.storageId).map((row) => [row.storageId!, row]),
  );
  handlerCode.value = '';
  handlerName.value = '';
  groupId.value = undefined;
  pageNum.value = 1;
  if (tabsList.value.length === 0) {
    const types = await handlerType();
    tabsList.value = types ?? [];
    tabsValue.value = tabsList.value[0] ?? '';
  }
  await getList();
}

async function getList() {
  if (!tabsValue.value) return;
  loading.value = true;
  try {
    const result = await handlerResult({
      handlerType: tabsValue.value,
      handlerCode: handlerCode.value || undefined,
      handlerName: handlerName.value || undefined,
      groupId: groupId.value,
      pageNum: pageNum.value,
      pageSize: pageSize.value,
    });
    tableList.value = result.handlerAuths.rows;
    total.value = result.handlerAuths.total;
    treeData.value = result.treeSelections ?? [];
  } finally {
    loading.value = false;
  }
}

function handleSelectionChange(
  keys: (number | string)[],
  rows: HandlerAuthVo[],
) {
  const next = new Map<string, HandlerAuthVo>();
  const keySet = new Set(keys.map(String));
  for (const [key, row] of selectedMap.value) {
    if (keySet.has(key)) next.set(key, row);
  }
  for (const row of rows) {
    if (row?.storageId && keySet.has(row.storageId)) {
      next.set(row.storageId, row);
    }
  }
  selectedMap.value = next;
}

function handleTabChange() {
  groupId.value = undefined;
  handlerCode.value = '';
  handlerName.value = '';
  pageNum.value = 1;
  getList();
}

function handleQuery() {
  pageNum.value = 1;
  getList();
}

function handleReset() {
  handlerCode.value = '';
  handlerName.value = '';
  groupId.value = undefined;
  pageNum.value = 1;
  getList();
}

function handleTreeSelect(keys: (number | string)[]) {
  groupId.value = keys.length > 0 ? String(keys[0]) : undefined;
  handleQuery();
}

function handlePageChange(page: number, size: number) {
  pageNum.value = page;
  pageSize.value = size;
  getList();
}

function handleRemove(storageId: string) {
  const next = new Map(selectedMap.value);
  next.delete(storageId);
  selectedMap.value = next;
}

function handleClear() {
  selectedMap.value = new Map();
}

function handleSubmit() {
  emit('finish', selectedRows.value);
  modalApi.close();
}
</script>

<template>
  <BasicModal>
    <div class="flex min-h-[560px] flex-col gap-3">
      <Tabs v-model:active-key="tabsValue" @change="handleTabChange">
        <TabPane v-for="item in tabsList" :key="item" :tab="item" />
      </Tabs>
      <div class="flex flex-1 gap-3">
        <div
          v-if="treeData.length > 0"
          class="bg-card w-[220px] shrink-0 overflow-auto rounded-lg p-2"
        >
          <Tree
            :tree-data="treeData"
            :field-names="treeFieldNames"
            block-node
            @select="handleTreeSelect"
          />
        </div>
        <div class="flex min-w-0 flex-1 flex-col gap-3">
          <div class="flex flex-wrap items-center gap-2">
            <Input
              v-model:value="handlerCode"
              placeholder="权限编码"
              class="w-[180px]"
              allow-clear
              @press-enter="handleQuery"
            />
            <Input
              v-model:value="handlerName"
              placeholder="权限名称"
              class="w-[180px]"
              allow-clear
              @press-enter="handleQuery"
            />
            <Button type="primary" @click="handleQuery">查询</Button>
            <Button @click="handleReset">重置</Button>
          </div>
          <Table
            :columns="columns"
            :data-source="tableList"
            :loading="loading"
            :row-selection="rowSelection"
            :pagination="{
              current: pageNum,
              pageSize,
              total,
              showSizeChanger: true,
              showTotal: (t: number) => `共 ${t} 条`,
              onChange: handlePageChange,
            }"
            row-key="storageId"
            size="small"
            :scroll="{ y: 360 }"
          />
          <div class="flex items-start gap-2">
            <span class="shrink-0 pt-1 text-sm">已选：</span>
            <div class="flex flex-1 flex-wrap gap-1">
              <Tag
                v-for="row in selectedRows"
                :key="row.storageId"
                closable
                @close="handleRemove(row.storageId!)"
              >
                {{ row.handlerName || row.storageId }}
              </Tag>
              <span v-if="selectedRows.length === 0" class="pt-1 opacity-50">
                暂无已选办理人
              </span>
            </div>
            <Button
              v-if="selectedRows.length > 0"
              size="small"
              @click="handleClear"
            >
              清空
            </Button>
          </div>
        </div>
      </div>
    </div>
  </BasicModal>
</template>
