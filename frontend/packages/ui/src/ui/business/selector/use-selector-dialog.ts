import type { SelectorItem } from '@mud/selectors';

import type { SelectorColumn, SelectorDialogProps, SelectorLabels } from './types';

import { computed, onBeforeUnmount, ref, useSlots, watch } from 'vue';

import { createSelectorStore } from '@mud/selectors';
import { useMudI18n } from '@mud/ui/locales';
import { message } from 'antdv-next';

import { useVbenModal } from '../../popup';
import { isRowInteractive, toTreeOptions } from './selector-dialog.helpers';

export interface SelectorDialogEmitter {
  degrade: () => void;
  finish: (items: SelectorItem[], keys: string[]) => void;
  updateOpen: (open: boolean) => void;
}

const PAGE_SIZE = 20;

/**
 * 选择弹窗的业务逻辑：数据源 store 接线、文案覆盖、筛选/分页/表格配置、
 * 提交确认链路与降级监听。视图层只保留模板与样式，便于单测直测派生状态。
 */
export function useSelectorDialog(
  props: SelectorDialogProps,
  emitter: SelectorDialogEmitter,
) {
  const { t } = useMudI18n();
  const slots = useSlots();
  const submitting = ref(false);
  const maxSelect = props.maxSelect ?? 0;

  const store = createSelectorStore({
    allowKeys: props.allowKeys,
    defaultStatus: props.defaultStatus,
    excludeKeys: props.excludeKeys,
    maxSelect,
    mode: props.mode,
    onLimitReached: () => {
      if (maxSelect > 0) {
        message.warning(text('limit', { max: maxSelect }));
      }
    },
    pageSize: PAGE_SIZE,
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
    setGroup,
    setKeyword,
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
        ? override.replaceAll(/\{(\w+)\}/g, (_match, name) =>
            String(args[name] ?? ''),
          )
        : override;
    }
    return t(`pages.components.selector.${key}`, args ?? {});
  }

  const selectedSet = computed(() => new Set(selectedKeys.value));
  const isSingle = computed(() => props.mode === 'single');

  const statusLabelMap = computed(() => {
    const map = new Map<string, string>(
      Object.entries(props.statusLabels ?? {}),
    );
    for (const option of props.statusOptions ?? []) {
      map.set(option.value, option.label);
    }
    return map;
  });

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
    const declared: SelectorColumn[] =
      props.columns && props.columns.length > 0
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
    pageSize: PAGE_SIZE,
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
    const declaredWidth = (props.columns ?? []).reduce(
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

  const [BasicModal, modalApi] = useVbenModal({
    contentClass: 'selector-dialog-content',
    onConfirm: handleOk,
    onOpenChange(isOpen) {
      if (!isOpen) {
        emitter.updateOpen(false);
      }
    },
  });

  function close() {
    void modalApi.close();
  }

  async function handleOk() {
    if (submitting.value) {
      return;
    }
    if (isSingle.value && selectedKeys.value.length === 0) {
      message.warning(text('selectRequired'));
      return;
    }
    const picked: SelectorItem[] = selectedRows.value.map(
      (entry) => entry.item ?? { key: entry.key, label: entry.key },
    );
    // 从二次确认开始就进入提交态，避免确认期间重复点击触发多次提交
    submitting.value = true;
    try {
      if (props.beforeSubmit && !(await props.beforeSubmit(picked))) {
        return;
      }
      if (props.submitHandler) {
        const result = await props.submitHandler(picked);
        if (result === false) {
          return;
        }
      }
      emitter.finish(picked, [...selectedKeys.value]);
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
      emitter.degrade();
      close();
    }
  });

  onBeforeUnmount(() => {
    // 释放 selector store 的防抖与进行中的请求代次，避免卸载后回写
    store.destroy();
  });

  return {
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
  };
}
