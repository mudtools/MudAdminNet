<script setup lang="ts">
import type { SelectorItem } from '@mud/selectors';

import type { SelectorDialogProps } from './types';

import { h } from 'vue';

import { CloseOutlined } from '@antdv-next/icons';
import {
  Button,
  Empty,
  Input,
  Select,
  Spin,
  Table,
  Tag,
  Tree,
} from 'antdv-next';

import { useSelectorDialog } from './use-selector-dialog';

const props = withDefaults(defineProps<SelectorDialogProps>(), {
  allowKeys: () => [],
  columns: () => [],
  defaultGroupId: undefined,
  defaultStatus: undefined,
  excludeKeys: () => [],
  initialKeys: () => [],
  maxSelect: 0,
  mode: 'multiple',
  okText: '',
  statusLabels: () => ({}),
  statusOptions: () => [],
  title: '',
});

const emit = defineEmits<{
  degrade: [];
  finish: [items: SelectorItem[], keys: string[]];
  'update:open': [open: boolean];
}>();

const {
  BasicModal,
  clearSingle,
  defaultCellText,
  error,
  groupId,
  groupTree,
  groupsError,
  groupsLoading,
  hasCellSlot,
  hasGroupPanel,
  isSingle,
  keyword,
  loadGroups,
  loading,
  pagination,
  remove,
  resetFilters,
  rowProps,
  rowSelection,
  rows,
  search,
  selectedGroupKeys,
  selectedKeys,
  selectedRows,
  setGroup,
  setKeyword,
  setPage,
  setStatus,
  singleSelection,
  status,
  store,
  submitting,
  tableColumns,
  tableScrollX,
  text,
} = useSelectorDialog(props, {
  degrade: () => emit('degrade'),
  finish: (items, keys) => emit('finish', items, keys),
  updateOpen: (open) => emit('update:open', open),
});

defineExpose({ store });
</script>
<template>
  <BasicModal
    :cancel-text="text('cancel')"
    :confirm-disabled="isSingle && selectedKeys.length === 0"
    :confirm-loading="submitting"
    :confirm-text="okText || text('confirm')"
    :title="title || text('title')"
    :width="1240"
  >
    <div class="selector">
      <div v-if="hasGroupPanel" class="selector__groups">
        <div class="selector__groups-header">
          <span>{{ text('group') }}</span>
          <Button
            v-if="groupId"
            size="small"
            type="link"
            @click="setGroup(undefined)"
          >
            {{ text('groupAll') }}
          </Button>
        </div>
        <div class="selector__groups-body">
          <Spin :spinning="groupsLoading">
            <div v-if="groupsError" class="selector__groups-error" role="alert">
              <span>{{ text('groupLoadFailed') }}</span>
              <Button size="small" type="link" @click="loadGroups()">
                {{ text('retry') }}
              </Button>
            </div>
            <Tree
              v-else
              :selected-keys="selectedGroupKeys"
              :tree-data="groupTree"
              block-node
              default-expand-all
              @select="
                (keys) =>
                  setGroup(keys.length > 0 ? String(keys[0]) : undefined)
              "
            />
          </Spin>
        </div>
      </div>

      <div class="selector__candidate">
        <div class="selector__filters">
          <Input
            :placeholder="text('keywordPlaceholder')"
            :value="keyword"
            allow-clear
            class="min-w-0 flex-1"
            @press-enter="search()"
            @update:value="setKeyword"
          />
          <Select
            v-if="statusOptions.length > 0"
            :options="statusOptions"
            :placeholder="text('allStatus')"
            :value="status"
            allow-clear
            class="w-[112px] shrink-0"
            @change="(value) => setStatus(value as string | undefined)"
          />
          <Button type="primary" @click="search()">{{ text('search') }}</Button>
          <Button @click="resetFilters">{{ text('reset') }}</Button>
        </div>

        <div
          v-if="isSingle && singleSelection"
          class="selector__single"
          data-testid="selector-single-selection"
        >
          <span class="selector__single-label">{{ text('selected') }}</span>
          <div class="selector__single-body">
            <span class="selector__single-value">
              {{ singleSelection.item?.label ?? singleSelection.key }}
            </span>
            <span
              v-if="singleSelection.item?.description"
              class="selector__single-sub"
            >
              {{ singleSelection.item.description }}
            </span>
            <Tag v-if="singleSelection.unresolved" color="warning">
              {{ text('unresolved') }}
            </Tag>
          </div>
          <Button danger size="small" type="link" @click="clearSingle">
            {{ text('clear') }}
          </Button>
        </div>

        <p v-if="error" class="selector__error" role="alert">
          {{ error }}
          <Button size="small" type="link" @click="search()">
            {{ text('retry') }}
          </Button>
        </p>

        <div
          class="selector__candidate-table bg-card min-h-0 flex-1 overflow-hidden rounded-lg"
        >
          <Spin :spinning="loading">
            <Table
              :columns="tableColumns"
              :data-source="rows"
              :on-row="rowProps"
              :pagination="pagination"
              :row-key="(record: SelectorItem) => record.key"
              :row-selection="rowSelection"
              :scroll="{ x: tableScrollX, y: 340 }"
              size="small"
              @change="
                (page: any) =>
                  setPage((page?.current as number | undefined) ?? 1)
              "
            >
              <template #bodyCell="{ column, record }">
                <template v-if="hasCellSlot(String(column.key))">
                  <slot
                    :name="`cell-${String(column.key)}`"
                    :item="record as SelectorItem"
                  />
                </template>
                <template v-else-if="column.key === 'label'">
                  <div class="selector__cell-title">{{ record.label }}</div>
                  <div v-if="record.description" class="selector__cell-sub">
                    {{ record.description }}
                  </div>
                </template>
                <template v-else>
                  {{
                    defaultCellText(String(column.key), record as SelectorItem)
                  }}
                </template>
              </template>
              <template #emptyText>
                <Empty
                  :description="text('empty')"
                  :image="Empty.PRESENTED_IMAGE_SIMPLE"
                />
              </template>
            </Table>
          </Spin>
        </div>
      </div>

      <div v-if="!isSingle" class="selector__selected">
        <div class="selector__selected-header">
          <div class="flex items-center gap-1.5 text-sm font-medium">
            <span>{{ text('selected') }}</span>
            <span class="selector__count">{{ selectedKeys.length }}</span>
          </div>
          <Button
            v-if="selectedKeys.length > 0"
            danger
            size="small"
            type="link"
            @click="store.clear()"
          >
            {{ text('clear') }}
          </Button>
        </div>
        <div class="selector__selected-body">
          <template v-if="selectedRows.length > 0">
            <div
              v-for="entry in selectedRows"
              :key="entry.key"
              class="selector__selected-item"
            >
              <div class="min-w-0 flex-1">
                <div class="truncate text-[13px]">
                  {{ entry.item?.label ?? entry.key }}
                </div>
                <div class="truncate text-[12px] opacity-50">
                  <template v-if="entry.item?.description">
                    {{ entry.item.description }}
                  </template>
                  <Tag v-else-if="entry.unresolved" color="warning">
                    {{ text('unresolved') }}
                  </Tag>
                </div>
              </div>
              <Button
                :icon="h(CloseOutlined)"
                size="small"
                type="text"
                @click="remove(entry.key)"
              />
            </div>
          </template>
          <Empty
            v-else
            :description="text('noSelected')"
            :image="Empty.PRESENTED_IMAGE_SIMPLE"
            class="mt-16"
          />
        </div>
      </div>
    </div>
  </BasicModal>
</template>

<style>
/* 弹窗内容区随视口收敛并占满可用高度，分组树与候选表格自适应剩余空间 */
.vben-modal .selector-dialog-content {
  height: 60vh;
  max-height: calc(100vh - 180px);
  overflow: hidden;
}

.vben-modal .selector-dialog-content > .vben-modal-content {
  height: 100%;
  min-height: 0;
}

.vben-modal.vben-modal-fullscreen .selector-dialog-content {
  height: 100%;
  max-height: none;
}
</style>

<style scoped>
.selector {
  display: flex;
  gap: 12px;
  height: 100%;
  min-height: 0;
}

.selector__groups {
  display: flex;
  flex: none;
  flex-direction: column;
  width: 220px;
  min-height: 0;
  padding: 12px;
  overflow: hidden;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: var(--ant-border-radius-lg);
}

.selector__groups-header {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: space-between;
  margin-bottom: 8px;
  font-size: 13px;
  font-weight: 500;
}

/* 分组树独立撑满剩余高度，保证三列卡片顶部/底部对齐 */
.selector__groups-body {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
}

.selector__groups-error {
  display: flex;
  flex-direction: column;
  gap: 4px;
  align-items: center;
  padding: 24px 4px;
  font-size: 12px;
  color: var(--ant-color-text-tertiary);
  text-align: center;
}

.selector__candidate {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-width: 0;
}

.selector__filters {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  margin-bottom: 12px;
}

.selector__error {
  margin: 0 0 8px;
  font-size: 13px;
  color: var(--ant-color-error);
}

.selector__single {
  display: flex;
  flex: none;
  gap: 8px;
  align-items: center;
  padding: 8px 12px;
  margin-bottom: 8px;
  font-size: 13px;
  background: var(--ant-color-fill-tertiary);
  border-radius: var(--ant-border-radius);
}

.selector__single-label {
  flex: none;
  color: var(--ant-color-text-secondary);
}

.selector__single-body {
  display: flex;
  flex: 1;
  gap: 6px;
  align-items: center;
  min-width: 0;
}

.selector__single-value {
  overflow: hidden;
  text-overflow: ellipsis;
  font-weight: 500;
  white-space: nowrap;
}

.selector__single-sub {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: 12px;
  color: var(--ant-color-text-tertiary);
  white-space: nowrap;
}

/* 表格与分页撑满候选区，避免卡片底部出现留白 */
.selector__candidate-table {
  display: flex;
  flex-direction: column;
}

/* antdv-next 的 Spin 包裹层类名是 .ant-spin（无 nested-loading），漏掉它整条伸缩链会断，
   表格退化为按内容高度收缩 */
.selector__candidate-table :deep(.ant-table-wrapper),
.selector__candidate-table :deep(.ant-spin),
.selector__candidate-table :deep(.ant-spin-container),
.selector__candidate-table :deep(.ant-table),
.selector__candidate-table :deep(.ant-table-container),
.selector__candidate-table :deep(.ant-table-content) {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.selector__candidate-table :deep(.ant-table-header) {
  flex: none;
}

/* scroll.y 只给表体设了 max-height/overflow-y；此处改为随容器伸展并按需滚动，
   分页才能贴住底部，空数据时也不会留下常显的滚动条轨道 */
.selector__candidate-table :deep(.ant-table-body) {
  flex: 1;
  min-height: 0;
  max-height: none !important;
  overflow-y: auto !important;
}

.selector__cell-title {
  font-size: 13px;
  font-weight: 500;
}

.selector__cell-sub {
  font-size: 12px;
  opacity: 0.5;
}

.selector__selected {
  display: flex;
  flex: none;
  flex-direction: column;
  width: 268px;
  overflow: hidden;
  background: var(--ant-color-bg-container);
  border: 1px solid var(--ant-color-border-secondary);
  border-radius: var(--ant-border-radius-lg);
}

.selector__selected-header {
  display: flex;
  flex: none;
  align-items: center;
  justify-content: space-between;
  padding: 10px 12px;
  border-bottom: 1px solid var(--ant-color-border-secondary);
}

.selector__count {
  min-width: 20px;
  padding: 0 6px;
  font-size: 12px;
  line-height: 18px;
  color: var(--ant-color-primary);
  text-align: center;
  background: var(--ant-color-primary-bg);
  border-radius: 9px;
}

.selector__selected-body {
  flex: 1;
  min-height: 0;
  padding: 8px;
  overflow-y: auto;
}

.selector__selected-item {
  display: flex;
  gap: 8px;
  align-items: center;
  padding: 6px 8px;
  border-radius: var(--ant-border-radius);
}

.selector__selected-item:hover {
  background: var(--ant-color-fill-tertiary);
}

:deep(.ant-table-row) {
  cursor: pointer;
}

:deep(.ant-table-row.selector__row--disabled) {
  cursor: not-allowed;
  opacity: 0.55;
}
</style>
