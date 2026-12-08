<script setup lang="ts">
import type { HandlerAuthVo, TreeVo } from '@/api/workflow/designer/model';
import type { TableProps } from 'antdv-next';

import type { Component } from 'vue';

import { computed, ref } from 'vue';

import { handlerResult, handlerType } from '@/api/workflow/designer';
import { useVbenModal } from '@/components';
import {
  ApartmentOutlined,
  CodeOutlined,
  IdcardOutlined,
  TeamOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { isNodeRuleFlag, permissionFlagLabel } from '@mud/workflow/core';
import {
  Button,
  Empty,
  Input,
  Table,
  TabPane,
  Tabs,
  Tag,
  Tree,
} from 'antdv-next';

defineOptions({ name: 'HandlerSelectModal' });

const emit = defineEmits<{
  /** 选择完成：回传已选办理人行（storageId + handlerName） */
  finish: [HandlerAuthVo[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.designer.handler.title'),
  confirmText: t('pages.workflow.designer.handler.confirm'),
  width: 1060,
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onOpened: handleOpened,
});

/**
 * 各办理人类型的展示口径。
 *
 * 后端 handler-result 对五类数据是同一套字段（handlerName/handlerCode/groupName），
 * 但语义完全不同：用户的 handlerName 是姓名、handlerCode 是账号；部门的 handlerCode 是部门 ID、
 * groupName 是上级部门。因此列标题、搜索占位、空状态与提示都要按类型切换，避免"权限名称/权限编码"
 * 这种源端残留叫法让使用者误解。
 *
 * hint 必须与后端实际筛选口径一致：
 * - 用户/岗位按"所属部门"精确筛选（不含下级）；
 * - 部门页签本身是树形层级，左侧树用于下钻查看直接下级。
 */
interface TypeMeta {
  /** 名称列标题 / 搜索占位 */
  nameKey: string;
  /** 编码列标题 / 搜索占位 */
  codeKey: string;
  /** 分组列标题；null 表示该类型没有分组维度（角色、SpEL） */
  groupKey: null | string;
  /** 是否展示创建时间（部门数据无创建时间） */
  time: boolean;
  /** 空状态里的业务对象名 */
  entityKey: string;
  /** 选择语义提示：让使用者知道选完以后谁真的能批 */
  hintKey: string;
}

const TYPE_META: Record<string, TypeMeta> = {
  用户: {
    nameKey: 'pages.workflow.designer.handler.type.user.name',
    codeKey: 'pages.workflow.designer.handler.type.user.code',
    groupKey: 'pages.workflow.designer.handler.type.user.group',
    time: true,
    entityKey: 'pages.workflow.designer.handler.type.user.entity',
    hintKey: 'pages.workflow.designer.handler.type.user.hint',
  },
  角色: {
    nameKey: 'pages.workflow.designer.handler.type.role.name',
    codeKey: 'pages.workflow.designer.handler.type.role.code',
    groupKey: null,
    time: true,
    entityKey: 'pages.workflow.designer.handler.type.role.entity',
    hintKey: 'pages.workflow.designer.handler.type.role.hint',
  },
  部门: {
    nameKey: 'pages.workflow.designer.handler.type.dept.name',
    codeKey: 'pages.workflow.designer.handler.type.dept.code',
    groupKey: 'pages.workflow.designer.handler.type.dept.group',
    time: false,
    entityKey: 'pages.workflow.designer.handler.type.dept.entity',
    hintKey: 'pages.workflow.designer.handler.type.dept.hint',
  },
  岗位: {
    nameKey: 'pages.workflow.designer.handler.type.post.name',
    codeKey: 'pages.workflow.designer.handler.type.post.code',
    groupKey: 'pages.workflow.designer.handler.type.post.group',
    time: true,
    entityKey: 'pages.workflow.designer.handler.type.post.entity',
    hintKey: 'pages.workflow.designer.handler.type.post.hint',
  },
  SpEL表达式: {
    nameKey: 'pages.workflow.designer.handler.type.spel.name',
    codeKey: 'pages.workflow.designer.handler.type.spel.code',
    groupKey: null,
    time: true,
    entityKey: 'pages.workflow.designer.handler.type.spel.entity',
    hintKey: 'pages.workflow.designer.handler.type.spel.hint',
  },
};

const DEFAULT_META: TypeMeta = {
  nameKey: 'pages.workflow.designer.handler.type.default.name',
  codeKey: 'pages.workflow.designer.handler.type.default.code',
  groupKey: 'pages.workflow.designer.handler.type.default.group',
  time: true,
  entityKey: 'pages.workflow.designer.handler.type.default.entity',
  hintKey: '',
};

/** 类型页签图标：未知类型不显示图标，避免后端新增类型时页签报错 */
const TYPE_ICONS: Record<string, Component> = {
  用户: UserOutlined,
  角色: TeamOutlined,
  部门: ApartmentOutlined,
  岗位: IdcardOutlined,
  SpEL表达式: CodeOutlined,
};

/** 办理人类型页签（后端 handler-type 下发） */
const tabsList = ref<string[]>([]);
const tabsValue = ref('');
const tabsLoading = ref(false);
/** 仅在接口异常时为 true；接口正常但返回空列表属于“暂无可选类型” */
const tabsError = ref(false);

const handlerCode = ref('');
const handlerName = ref('');
const groupId = ref<string | undefined>();

const tableList = ref<HandlerAuthVo[]>([]);
const treeData = ref<TreeVo[]>([]);
const loading = ref(false);
const listError = ref(false);
const total = ref(0);
const pageNum = ref(1);
const pageSize = ref(10);

/** 已选办理人（跨页、跨页签保留，storageId 唯一） */
const selectedMap = ref<Map<string, HandlerAuthVo>>(new Map());
const pickedRows = computed(() => [...selectedMap.value.values()]);
const pickedKeys = computed(() => [...selectedMap.value.keys()]);

/**
 * 节点级规则（发起人/直属上级/部门负责人/逐级审批）。
 *
 * 这些标识只能由审批节点面板的快捷入口写入，本弹窗任何页签都选不到，因此：
 * 只读展示、不参与“清空”、提交时原样带回，避免误删已在途流程的审批规则。
 */
const nodeRuleRows = ref<HandlerAuthVo[]>([]);
/** 打开弹窗时的原始顺序，提交时按它排序，避免标签顺序跳动 */
const initialOrder = ref<string[]>([]);
/** 打开时是否已存在「本页可选」的项目：只在确实会被清空时才提示 */
const hadInitialPicked = ref(false);

/** 左侧部门树受控选中项（清空筛选时同步取消高亮） */
const selectedTreeKeys = ref<string[]>([]);

const meta = computed<TypeMeta>(
  () => TYPE_META[tabsValue.value] ?? DEFAULT_META,
);

const showTree = computed(() => treeData.value.length > 0);

const hasFilter = computed(
  () =>
    Boolean(handlerName.value.trim()) ||
    Boolean(handlerCode.value.trim()) ||
    Boolean(groupId.value),
);

const selectedDeptName = computed(() =>
  groupId.value
    ? (findTreeNode(treeData.value, groupId.value)?.name ?? '')
    : '',
);

const emptyDescription = computed(() => {
  if (listError.value) return t('pages.workflow.designer.handler.loadFailed');
  if (hasFilter.value)
    return t('pages.workflow.designer.handler.noMatch', {
      entity: t(meta.value.entityKey),
    });
  return t('pages.workflow.designer.handler.empty', {
    entity: t(meta.value.entityKey),
  });
});

const columns = computed<TableProps['columns']>(() => {
  const current = meta.value;
  const list: TableProps['columns'] = [
    {
      title: t(current.nameKey),
      dataIndex: 'handlerName',
      width: 240,
      ellipsis: true,
    },
    {
      title: t(current.codeKey),
      dataIndex: 'handlerCode',
      ellipsis: true,
    },
  ];
  if (current.groupKey) {
    list.push({
      title: t(current.groupKey),
      dataIndex: 'groupName',
      width: 150,
      ellipsis: true,
      className: 'text-muted-foreground',
    });
  }
  if (current.time) {
    list.push({
      title: t('pages.workflow.designer.handler.createTime'),
      dataIndex: 'createTime',
      width: 170,
      render: (value) => formatDateTime(value) || '-',
    });
  }
  return list;
});

const rowSelection = computed<TableProps['rowSelection']>(() => ({
  type: 'checkbox',
  selectedRowKeys: pickedKeys.value,
  preserveSelectedRowKeys: true,
  onChange: handleSelectionChange,
}));

const pagination = computed<TableProps['pagination']>(() => ({
  current: pageNum.value,
  pageSize: pageSize.value,
  total: total.value,
  showSizeChanger: true,
  showQuickJumper: true,
  showTotal: (value: number) =>
    t('pages.workflow.designer.handler.paginationTotal', { total: value }),
  onChange: handlePageChange,
}));

const treeFieldNames = { key: 'id', title: 'name', children: 'children' };

function findTreeNode(nodes: TreeVo[], id: string): TreeVo | undefined {
  for (const node of nodes) {
    if (String(node.id) === id) return node;
    const hit = findTreeNode(node.children ?? [], id);
    if (hit) return hit;
  }
  return undefined;
}

async function handleOpened() {
  const data = (modalApi.getData() ?? {}) as {
    selected?: HandlerAuthVo[];
    tab?: string;
  };
  const rows = (data.selected ?? []).filter((row) => Boolean(row?.storageId));
  initialOrder.value = [...new Set(rows.map((row) => row.storageId!))];
  const ruleMap = new Map<string, HandlerAuthVo>();
  for (const row of rows) {
    if (isNodeRuleFlag(row.storageId)) ruleMap.set(row.storageId!, row);
  }
  nodeRuleRows.value = [...ruleMap.values()];
  const pickableRows = rows.filter((row) => !isNodeRuleFlag(row.storageId));
  hadInitialPicked.value = pickableRows.length > 0;
  selectedMap.value = new Map(pickableRows.map((row) => [row.storageId!, row]));

  handlerCode.value = '';
  handlerName.value = '';
  groupId.value = undefined;
  selectedTreeKeys.value = [];
  treeData.value = [];
  tableList.value = [];
  total.value = 0;
  listError.value = false;
  pageNum.value = 1;

  await syncTabs(data.tab);
  await getList();
}

/** 首次打开拉取类型；后续打开沿用缓存，但始终优先用调用方指定的页签 */
async function syncTabs(tab?: string) {
  if (tabsList.value.length > 0) {
    tabsValue.value =
      tab && tabsList.value.includes(tab)
        ? tab
        : tabsList.value.includes(tabsValue.value)
          ? tabsValue.value
          : (tabsList.value[0] ?? '');
    return;
  }
  await reloadTabs(tab);
}

async function reloadTabs(tab?: string) {
  tabsLoading.value = true;
  tabsError.value = false;
  try {
    const types = await handlerType();
    tabsList.value = (types ?? []).filter((item) => Boolean(item));
    tabsValue.value =
      tab && tabsList.value.includes(tab) ? tab : (tabsList.value[0] ?? '');
  } catch {
    tabsList.value = [];
    tabsValue.value = '';
    tabsError.value = true;
  } finally {
    tabsLoading.value = false;
  }
}

async function handleReloadTabs() {
  await reloadTabs();
  await getList();
}

/**
 * 列表请求序号：切页签/查询/翻页会并发发起，只有最新一次的响应可以落到界面上，
 * 否则旧响应会覆盖新页签的数据（列头已变、数据还是上一类）。
 */
let listSeq = 0;

async function getList() {
  const currentType = tabsValue.value;
  if (!currentType) return;
  const seq = ++listSeq;
  loading.value = true;
  listError.value = false;
  try {
    const result = await handlerResult({
      handlerType: currentType,
      handlerCode: handlerCode.value.trim() || undefined,
      handlerName: handlerName.value.trim() || undefined,
      groupId: groupId.value,
      pageNum: pageNum.value,
      pageSize: pageSize.value,
    });
    if (seq !== listSeq) return;
    tableList.value = result.handlerAuths?.rows ?? [];
    total.value = result.handlerAuths?.total ?? 0;
    treeData.value = result.treeSelections ?? [];
  } catch {
    if (seq !== listSeq) return;
    tableList.value = [];
    total.value = 0;
    listError.value = true;
  } finally {
    if (seq === listSeq) {
      loading.value = false;
    }
  }
}

function resetFilters() {
  handlerCode.value = '';
  handlerName.value = '';
  groupId.value = undefined;
  selectedTreeKeys.value = [];
}

function handleTabChange(key: number | string) {
  tabsValue.value = String(key);
  resetFilters();
  treeData.value = [];
  tableList.value = [];
  total.value = 0;
  listError.value = false;
  pageNum.value = 1;
  getList();
}

function handleQuery() {
  pageNum.value = 1;
  getList();
}

function handleReset() {
  resetFilters();
  pageNum.value = 1;
  getList();
}

/** 取消部门筛选（保留关键字） */
function handleTreeReset() {
  groupId.value = undefined;
  selectedTreeKeys.value = [];
  handleQuery();
}

function handleTreeSelect(keys: (number | string)[]) {
  selectedTreeKeys.value = keys.map(String);
  groupId.value = keys.length > 0 ? String(keys[0]) : undefined;
  handleQuery();
}

function handlePageChange(page: number, size: number) {
  pageNum.value = page;
  pageSize.value = size;
  getList();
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

/** 单行选中状态取反（点击行与勾选框共用） */
function toggleRow(row: HandlerAuthVo) {
  const storageId = row.storageId;
  if (!storageId) return;
  const next = new Map(selectedMap.value);
  if (next.has(storageId)) {
    next.delete(storageId);
  } else {
    next.set(storageId, row);
  }
  selectedMap.value = next;
}

/** 整行可点：勾选区域内交给 rowSelection，避免一次点击被处理两次 */
function handleRowClick(row: HandlerAuthVo, event: MouseEvent) {
  const target = event.target as HTMLElement | null;
  if (target?.closest('.ant-table-selection-column, .ant-checkbox-wrapper')) {
    return;
  }
  toggleRow(row);
}

function rowProps(row: Record<string, any>) {
  return {
    class: 'cursor-pointer',
    onClick: (event: MouseEvent) => handleRowClick(row as HandlerAuthVo, event),
  };
}

/** 已选标签的类型前缀：允许跨页签混选时区分来源 */
function typeLabel(storageId?: string): string {
  if (!storageId) return '';
  if (storageId.startsWith('role:'))
    return t('pages.workflow.designer.handler.type.role.entity');
  if (storageId.startsWith('dept:'))
    return t('pages.workflow.designer.handler.type.dept.entity');
  if (storageId.startsWith('post:'))
    return t('pages.workflow.designer.handler.type.post.entity');
  if (storageId.startsWith('$') || storageId.startsWith('#'))
    return t('pages.workflow.designer.handler.expressionLabel');
  return t('pages.workflow.designer.handler.type.user.entity');
}

function handleRemove(storageId: string) {
  const next = new Map(selectedMap.value);
  next.delete(storageId);
  selectedMap.value = next;
}

/** 清空只影响本弹窗可选的项目，节点级规则保持不变 */
function handleClear() {
  selectedMap.value = new Map();
}

/** 提交：节点规则 + 可选项，按打开时的原始顺序回填，新增项追加在末尾 */
function handleSubmit() {
  const merged = new Map<string, HandlerAuthVo>();
  for (const row of nodeRuleRows.value) {
    if (row.storageId) merged.set(row.storageId, row);
  }
  for (const row of pickedRows.value) {
    if (row.storageId) merged.set(row.storageId, row);
  }

  const ordered: HandlerAuthVo[] = [];
  for (const storageId of initialOrder.value) {
    const row = merged.get(storageId);
    if (!row) continue;
    ordered.push(row);
    merged.delete(storageId);
  }
  ordered.push(...merged.values());

  emit('finish', ordered);
  modalApi.close();
}
</script>

<template>
  <BasicModal>
    <!-- 高度随视口收敛：小屏不出界，大屏保持原 600px 观感 -->
    <div
      class="flex flex-col gap-2"
      style="height: clamp(320px, calc(100vh - 220px), 600px)"
    >
      <!-- 类型页签：切换类型即重置筛选条件与部门树选中 -->
      <Tabs
        v-if="tabsList.length > 0"
        v-model:active-key="tabsValue"
        class="shrink-0"
        size="small"
        @change="handleTabChange"
      >
        <TabPane v-for="item in tabsList" :key="item" :tab="item">
          <template v-if="TYPE_ICONS[item]" #icon>
            <component :is="TYPE_ICONS[item]" />
          </template>
        </TabPane>
      </Tabs>

      <p
        v-if="tabsValue && meta.hintKey"
        class="text-muted-foreground shrink-0 text-xs leading-5"
      >
        {{ t(meta.hintKey) }}
      </p>

      <!-- 类型接口失败/为空时的兜底，避免弹窗一片空白 -->
      <div v-if="!tabsValue" class="flex flex-1 items-center justify-center">
        <Empty
          :description="
            tabsLoading
              ? $t('pages.workflow.designer.handler.loadingTypes')
              : tabsError
                ? $t('pages.workflow.designer.handler.typesLoadFailed')
                : $t('pages.workflow.designer.handler.typesEmpty')
          "
        >
          <Button v-if="!tabsLoading" size="small" @click="handleReloadTabs">
            {{ $t('pages.workflow.designer.handler.reload') }}
          </Button>
        </Empty>
      </div>

      <template v-else>
        <div class="flex min-h-0 flex-1 gap-3">
          <!-- 左侧部门树：仅用户/部门/岗位下由后端下发；切换页签重新挂载以恢复默认展开 -->
          <aside
            v-if="showTree"
            :key="tabsValue"
            class="border-border flex w-[210px] shrink-0 flex-col overflow-hidden rounded-lg border border-solid"
          >
            <div
              class="border-border flex h-9 shrink-0 items-center justify-between gap-1 border-b border-solid pr-1 pl-2.5"
            >
              <span
                class="min-w-0 truncate text-xs"
                :title="
                  selectedDeptName
                    ? $t('pages.workflow.designer.handler.filterCurrentDept', {
                        name: selectedDeptName,
                      })
                    : $t('pages.workflow.designer.handler.filterByDept')
                "
              >
                <span class="font-medium">{{
                  $t('pages.workflow.designer.handler.filterByDept')
                }}</span>
                <span v-if="selectedDeptName" class="text-muted-foreground">
                  ：{{ selectedDeptName }}
                </span>
              </span>
              <Button
                v-if="groupId"
                type="link"
                size="small"
                class="shrink-0 px-1"
                @click="handleTreeReset"
              >
                {{ $t('pages.workflow.designer.handler.clearFilter') }}
              </Button>
            </div>
            <div class="min-h-0 flex-1 overflow-auto p-1">
              <Tree
                :tree-data="treeData"
                :field-names="treeFieldNames"
                :selected-keys="selectedTreeKeys"
                block-node
                default-expand-all
                @select="handleTreeSelect"
              />
            </div>
          </aside>

          <div class="flex min-w-0 flex-1 flex-col gap-2">
            <!-- 筛选区：一行内联，宽度固定，避免被 antd 的 100% 宽度撑满换行 -->
            <div class="flex shrink-0 flex-wrap items-center gap-2">
              <Input
                v-model:value="handlerName"
                :placeholder="
                  $t('pages.workflow.designer.handler.searchField', {
                    field: $t(meta.nameKey),
                  })
                "
                style="width: 200px"
                allow-clear
                @press-enter="handleQuery"
              />
              <Input
                v-model:value="handlerCode"
                :placeholder="
                  $t('pages.workflow.designer.handler.searchField', {
                    field: $t(meta.codeKey),
                  })
                "
                style="width: 200px"
                allow-clear
                @press-enter="handleQuery"
              />
              <Button type="primary" @click="handleQuery">
                {{ $t('pages.common.query') }}
              </Button>
              <Button :disabled="!hasFilter" @click="handleReset">
                {{ $t('pages.common.reset') }}
              </Button>
            </div>

            <!-- 表格区铺满剩余高度：表头固定、表体滚动、分页贴底（样式见文末） -->
            <div class="handler-table-region min-h-0 flex-1">
              <Table
                :columns="columns"
                :data-source="tableList"
                :loading="loading"
                :pagination="pagination"
                :row-selection="rowSelection"
                :on-row="rowProps"
                :scroll="{ y: '100%' }"
                row-key="storageId"
                size="small"
              >
                <template #emptyText>
                  <Empty :description="emptyDescription">
                    <Button v-if="listError" size="small" @click="getList">
                      {{ $t('pages.workflow.designer.handler.reload') }}
                    </Button>
                  </Empty>
                </template>
              </Table>
            </div>
          </div>
        </div>

        <!-- 已选区固定在底部：跨页/跨页签选择后始终可见、可移除 -->
        <div
          class="bg-muted/50 border-border mt-1 flex max-h-[92px] min-h-[52px] shrink-0 items-start gap-2 overflow-auto rounded-lg border border-solid px-3 py-2"
        >
          <span class="text-muted-foreground shrink-0 text-xs leading-5">
            {{
              $t('pages.workflow.designer.handler.selectedCount', {
                total: pickedRows.length,
              })
            }}
          </span>
          <div class="flex min-w-0 flex-1 flex-wrap items-center gap-1">
            <template v-if="nodeRuleRows.length > 0">
              <span class="text-muted-foreground shrink-0 text-xs leading-5">
                {{ $t('pages.workflow.designer.handler.nodeRuleLabel') }}
              </span>
              <Tag
                v-for="row in nodeRuleRows"
                :key="row.storageId"
                :title="$t('pages.workflow.designer.handler.nodeRuleTip')"
              >
                {{ permissionFlagLabel(row.storageId!, undefined) }}
              </Tag>
            </template>
            <Tag
              v-for="row in pickedRows"
              :key="row.storageId"
              closable
              @close="handleRemove(row.storageId!)"
            >
              <span class="opacity-60">{{ typeLabel(row.storageId) }}</span>
              <span class="ml-1">{{ row.handlerName || row.storageId }}</span>
            </Tag>
            <span
              v-if="pickedRows.length === 0"
              class="text-muted-foreground text-xs leading-5"
            >
              {{
                nodeRuleRows.length > 0
                  ? $t('pages.workflow.designer.handler.noPickedWithRules')
                  : $t('pages.workflow.designer.handler.pickTip')
              }}
            </span>
            <span
              v-if="pickedRows.length === 0 && hadInitialPicked"
              class="text-xs leading-5 text-red-500"
            >
              {{ $t('pages.workflow.designer.handler.clearWillEmpty') }}
            </span>
          </div>
          <Button
            v-if="pickedRows.length > 0"
            type="link"
            size="small"
            class="shrink-0 px-1"
            @click="handleClear"
          >
            {{ $t('pages.workflow.designer.handler.clear') }}
          </Button>
        </div>
      </template>
    </div>
  </BasicModal>
</template>

<style scoped>
/*
 * 表格自适应高度：antd 的 scroll.y 只是表体的 max-height，行数少时表格会缩到内容高度，
 * 分页上方留白。这里把 wrapper/spin/table 全部改为纵向 flex，由表体吃掉剩余空间，
 * 页签切换、空数据、小屏都保持「表头固定 + 分页贴底」。
 */
.handler-table-region :deep(.ant-table-wrapper) {
  display: flex;
  flex-direction: column;
  height: 100%;
}

.handler-table-region :deep(.ant-spin),
.handler-table-region :deep(.ant-spin-container),
.handler-table-region :deep(.ant-table),
.handler-table-region :deep(.ant-table-container) {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
}

.handler-table-region :deep(.ant-table-header),
.handler-table-region :deep(.ant-table-pagination) {
  flex: none;
}

.handler-table-region :deep(.ant-table-body) {
  flex: 1;
  min-height: 0;
}
</style>
