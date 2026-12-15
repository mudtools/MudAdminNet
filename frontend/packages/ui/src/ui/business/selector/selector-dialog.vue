<script setup lang="ts">
import type {
  SelectorGroup,
  SelectorItem,
  SelectorMode,
  SelectorSource,
} from '@mud/selectors';

import type {
  SelectorColumn,
  SelectorLabels,
  SelectorStatusOption,
} from './types';

import { computed, h, ref, useSlots, watch } from 'vue';

import { CloseOutlined } from '@antdv-next/icons';
import { createSelectorStore } from '@mud/selectors';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Button,
  Empty,
  Input,
  message,
  Select,
  Spin,
  Table,
  Tag,
  Tree,
} from 'antdv-next';

import { useVbenModal } from '../../popup';

const props = withDefaults(
  defineProps<{
    /** 允许范围（如授权名单）；为空表示不限制 */
    allowKeys?: string[];
    /** 提交前确认；返回 false 中止（如未发布内容二次确认） */
    beforeSubmit?: (items: SelectorItem[]) => boolean | Promise<boolean>;
    columns?: SelectorColumn[];
    /** 分组树的打开项；为空表示全部 */
    defaultGroupId?: string;
    defaultStatus?: string;
    excludeKeys?: string[];
    initialKeys?: string[];
    labels?: SelectorLabels;
    maxSelect?: number;
    mode?: SelectorMode;
    okText?: string;
    open: boolean;
    source: SelectorSource;
    /** 仅渲染用的状态文案（不生成筛选项，用于客户端合成状态，如导入态） */
    statusLabels?: Record<string, string>;
    /** 状态筛选项（同时参与列表标签渲染）；为空表示不提供筛选 */
    statusOptions?: SelectorStatusOption[];
    /** 自定义提交动作；返回 false 时保持弹窗打开（如批量导入失败） */
    submitHandler?: (
      items: SelectorItem[],
    ) => boolean | Promise<boolean | void> | void;
    title?: string;
  }>(),
  {
    allowKeys: () => [],
    defaultStatus: undefined,
    defaultGroupId: undefined,
    excludeKeys: () => [],
    initialKeys: () => [],
    maxSelect: 0,
    mode: 'multiple',
    okText: '',
    statusOptions: () => [],
    statusLabels: () => ({}),
    title: '',
    columns: () => [],
  },
);

const emit = defineEmits<{
  degrade: [];
  finish: [items: SelectorItem[], keys: string[]];
  'update:open': [open: boolean];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};
const slots = useSlots();

const submitting = ref(false);

const store = createSelectorStore({
  allowKeys: props.allowKeys,
  defaultStatus: props.defaultStatus,
  excludeKeys: props.excludeKeys,
  maxSelect: props.maxSelect,
  mode: props.mode,
  onLimitReached: () => {
    if (props.maxSelect > 0) {
      message.warning(text('limit', { max: props.maxSelect }));
    }
  },
  pageSize: 20,
  source: props.source,
});
const {
  error,
  groupId,
  groups,
  groupsError,
  groupsLoading,
  itemOf,
  keyword,
  limitReached,
  loadGroups,
  loading,
  pageNum,
  remove,
  reset,
  resolveMissing,
  rows,
  search,
  selectedKeys,
  setKeyword,
  setGroup,
  setPage,
  setSelected,
  setStatus,
  sourceState,
  status,
  toggle,
  total,
} = store;

/** 文案优先级：props 覆盖 > 通用词条 */
function text(key: keyof SelectorLabels, args?: Record<string, unknown>) {
  const override = props.labels?.[key];
  if (override) {
    return args
      ? override.replaceAll(/\{(\w+)\}/g, (_m, name) =>
          String(args[name] ?? ''),
        )
      : override;
  }
  return t(`pages.components.selector.${key}`, args ?? {});
}

const selectedSet = computed(() => new Set(selectedKeys.value));
const isSingle = computed(() => props.mode === 'single');

const statusLabelMap = computed(() => {
  const map = new Map<string, string>(Object.entries(props.statusLabels));
  for (const option of props.statusOptions) {
    map.set(option.value, option.label);
  }
  return map;
});

interface TreeOption {
  key: string;
  label: string;
  icon: string;
  title: ReturnType<typeof h>;
  children?: TreeOption[];
}

const FALLBACK_GROUP_ICON = 'lucide:folder-open';

function toTreeOptions(nodes?: SelectorGroup[]): TreeOption[] {
  return (nodes ?? []).map((node) => ({
    children: node.children?.length ? toTreeOptions(node.children) : undefined,
    icon: node.icon || FALLBACK_GROUP_ICON,
    key: node.key,
    label: node.label,
    title: h('span', { class: 'flex min-w-0 items-center gap-1.5' }, [
      h(IconifyIcon, {
        class: 'text-muted-foreground size-3.5 shrink-0',
        icon: node.icon || FALLBACK_GROUP_ICON,
      }),
      h('span', { class: 'truncate' }, node.label),
    ]),
  }));
}

/** 分组节点统一在标题前渲染图标，保持父子树节点对齐且不会出现占位标题 */
const groupTree = computed(() => toTreeOptions(groups.value));
const hasGroups = computed(() => groupTree.value.length > 0);
const hasGroupPanel = computed(
  () => hasGroups.value || Boolean(groupsError.value),
);
const selectedGroupKeys = computed(() =>
  groupId.value ? [groupId.value] : [],
);

const tableColumns = computed(() => {
  const declared =
    props.columns.length > 0
      ? props.columns
      : [{ key: 'label', title: text('itemColumn') }];
  return declared.map((column) => ({
    dataIndex: column.key,
    key: column.key,
    title: column.title,
    width: column.width,
  }));
});

const rowSelection = computed(() => ({
  getCheckboxProps: (record: SelectorItem) => ({
    disabled:
      (record.disabled && !selectedSet.value.has(record.key)) ||
      (limitReached.value && !selectedSet.value.has(record.key)),
  }),
  onChange: (keys: (number | string)[], picked: SelectorItem[]) => {
    setSelected(keys.map(String), picked);
  },
  preserveSelectedRowKeys: true,
  selectedRowKeys: selectedKeys.value,
  type: (isSingle.value ? 'radio' : 'checkbox') as 'checkbox' | 'radio',
}));

const pagination = computed(() => ({
  current: pageNum.value,
  hideOnSinglePage: true,
  pageSize: 20,
  showQuickJumper: true,
  showSizeChanger: false,
  showTotal: (value: number) =>
    t('pages.components.selector.total', { count: value }),
  total: total.value,
}));

/**
 * 候选表格的最小内容宽度：固定宽列之和 + 勾选列。
 *
 * 只设 scroll.y 时表格被压进 flex 容器可用宽度，自动列会按 min-content 折行；
 * 这里显式给出横向滚动阈值，保证多列表格始终按声明宽度完整展示。
 */
const tableScrollX = computed(() => {
  const declaredWidth = props.columns.reduce(
    (sum, column) => sum + (column.width ?? 0),
    0,
  );
  return Math.max(declaredWidth + 32, 640);
});

/** 已选面板：未解析的 key 用 key 占位并给出提示，不隐藏也不阻断提交 */
const selectedRows = computed(() =>
  selectedKeys.value.map((key) => ({
    item: itemOf(key),
    key,
    unresolved: store.isUnresolved(key),
  })),
);
const singleSelection = computed(() => selectedRows.value[0]);

function clearSingle() {
  const [entry] = selectedRows.value;
  if (entry) {
    remove(entry.key);
  }
}

/** 行内交互控件自行处理勾选，避免行点击与勾选事件重复切换 */
function isRowInteractive(target: EventTarget | null) {
  const element = target instanceof Element ? target : null;
  if (!element) {
    return false;
  }
  return Boolean(
    element.closest(
      '.ant-table-selection-column, a, button, input, label, select, textarea, [role="button"]',
    ),
  );
}

function isRowSelectable(record: SelectorItem) {
  return !(record.disabled && !selectedSet.value.has(record.key));
}

function handleRowClick(record: SelectorItem, event: MouseEvent) {
  if (isRowInteractive(event.target) || !isRowSelectable(record)) {
    return;
  }
  toggle(record);
}

function rowProps(record: SelectorItem) {
  return {
    className: isRowSelectable(record)
      ? 'selector__row'
      : 'selector__row selector__row--disabled',
    onClick: (event: MouseEvent) => handleRowClick(record, event),
  };
}

function defaultCellText(columnKey: string, record: SelectorItem) {
  if (columnKey === 'label') {
    return record.label;
  }
  if (columnKey === 'description') {
    return record.description ?? '';
  }
  if (columnKey === 'status') {
    return record.status
      ? (statusLabelMap.value.get(record.status) ?? record.status)
      : '';
  }
  // 其余列直接读原始行，避免每个调用点都写一遍取值插槽
  const raw = record.raw as Record<string, unknown> | undefined;
  const value = raw?.[columnKey];
  return value === null || value === undefined ? '' : String(value);
}

function hasCellSlot(columnKey: string) {
  return Boolean(slots[`cell-${columnKey}`]);
}

function resetFilters() {
  keyword.value = '';
  status.value = props.defaultStatus || undefined;
  groupId.value = props.defaultGroupId;
  pageNum.value = 1;
  void search();
}

function close() {
  void modalApi.close();
}

async function handleOk() {
  if (isSingle.value && selectedKeys.value.length === 0) {
    message.warning(text('selectRequired'));
    return;
  }
  const picked: SelectorItem[] = selectedRows.value.map(
    (entry) => entry.item ?? { key: entry.key, label: entry.key },
  );
  if (props.beforeSubmit && !(await props.beforeSubmit(picked))) {
    return;
  }
  submitting.value = true;
  try {
    if (props.submitHandler) {
      const result = await props.submitHandler(picked);
      if (result === false) {
        return;
      }
    }
    emit('finish', picked, [...selectedKeys.value]);
    close();
  } catch (caught) {
    // 服务端中文错误直接透传（停用、无权限、超上限均由后端裁决）
    message.error(
      caught instanceof Error ? caught.message : text('loadFailed'),
    );
  } finally {
    submitting.value = false;
  }
}

const [BasicModal, modalApi] = useVbenModal({
  contentClass: 'selector-dialog-content',
  onConfirm: handleOk,
  onOpenChange(isOpen) {
    if (!isOpen) {
      emit('update:open', false);
    }
  },
});

watch(
  () => props.open,
  (open) => {
    if (!open) {
      void modalApi.close();
      return;
    }
    modalApi.open();
    reset();
    setSelected(props.initialKeys ?? []);
    void resolveMissing();
    void loadGroups();
    void search();
  },
  { immediate: true },
);

// 数据源在运行期被判定不可用（403）时，把控制权交回调用方：字段据此退化为 ID 输入
watch(sourceState, (state) => {
  if (state === 'degraded') {
    message.warning(text('unavailable'));
    emit('degrade');
    close();
  }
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
