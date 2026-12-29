<!-- eslint-disable no-use-before-define -->
<script setup lang="ts">
import type { Recordable } from '@/types';
import type { MenuProps, RadioChangeEvent } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import type { CategoryTreeAction } from './category-tree.types';

import { computed, h, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import { categoryRemove } from '@/api/workflow/category';
import {
  unPublishList,
  workflowDefinitionActive,
  workflowDefinitionCopy,
  workflowDefinitionDelete,
  workflowDefinitionExport,
  workflowDefinitionList,
  workflowDefinitionPublish,
  workflowDefinitionUnPublish,
} from '@/api/workflow/definition';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { ApiSwitch } from '@/components/global';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import { getBodyPopupContainer } from '@/utils';
import { downloadByData } from '@/utils/file/download';
import {
  DeleteOutlined,
  PlusOutlined,
  RocketOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Dropdown, Popconfirm, RadioGroup, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import categoryModal from '../category/category-modal.vue';
import StartScopeModalComponent from '../components/start-scope-modal.vue';
import CategoryTree from './category-tree.vue';
import { PublishStatusEnum } from './constant';
import { columns } from './data';
import processDefinitionDeployModal from './process-definition-deploy-modal.vue';
import processDefinitionModal from './process-definition-modal.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof SearchForm>>();

/** 行内动作按权限码显隐（与后端 [RequirePermission] 一一对应） */
const { hasAccessByCodes } = useAccess();

/** 分类树「⋯」菜单项：按页面上下文与权限码裁剪，组件不感知权限 */
const categoryActions = computed<CategoryTreeAction[]>(() => {
  const actions: CategoryTreeAction[] = [];
  if (hasAccessByCodes(['workflow:definition:scope'])) {
    actions.push('start-scope');
  }
  if (hasAccessByCodes(['workflow:category:edit'])) {
    actions.push('rename');
  }
  if (hasAccessByCodes(['workflow:category:add'])) {
    actions.push('create-child');
  }
  if (hasAccessByCodes(['workflow:category:remove'])) {
    actions.push('remove');
  }
  return actions;
});

// 左边部门用
const selectedCode = ref<number[] | string[]>([]);
const categoryTreeRef = ref<InstanceType<typeof CategoryTree>>();

// 缓存最近一次搜索参数，分类树切换时重新查询用
const currentSearchParams = ref<Record<string, any>>({});

const tableLoading = ref(false);

// 左边的切换
const statusOptions = computed(() => [
  {
    label: t('pages.workflow.processDefinition.publishedTab'),
    value: 1,
  },
  {
    label: t('pages.workflow.processDefinition.unpublishedTab'),
    value: 0,
  },
]);
const currentStatus = ref(1);
const currentTableApi = computed(() => {
  if (currentStatus.value === 1) {
    return workflowDefinitionList;
  }
  return unPublishList;
});

const gridOptions = withDefaultVxeGridOptions<Recordable<any>>({
  checkboxConfig: {
    // 高亮
    highlight: true,
    // 翻页时保留选中状态
    reserve: true,
    // 点击行选中
    trigger: 'default',
  },
  columns,
  height: 'auto',
  keepSource: true,
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        tableLoading.value = true;
        try {
          // 部门树选择处理
          if (selectedCode.value.length === 1) {
            values.category = selectedCode.value[0];
          } else {
            Reflect.deleteProperty(values, 'category');
          }

          return await currentTableApi.value({
            pageNum: page.currentPage,
            pageSize: page.pageSize,
            ...values,
          });
        } finally {
          tableLoading.value = false;
        }
      },
    },
  },
  headerCellConfig: {
    height: 44,
  },
  cellConfig: {
    height: 56,
  },
  rowConfig: {
    keyField: 'id',
  },
  id: 'workflow-definition-index',
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
});

const gridEvents: VxeGridListeners = {
  checkboxAll: syncCheckedRows,
  checkboxChange: syncCheckedRows,
};

const tableRef = useTemplateRef<VxeGridInstance<Recordable<any>>>('tableRef');
const { query, reload } = useTableQuery(
  searchFormRef,
  tableRef,
  syncCheckedRows,
);
const checkedRows = ref<Recordable<any>[]>([]);

async function handleStatusChange(e: RadioChangeEvent) {
  currentStatus.value = e.target.value as number;
  await reload();
}

/**
 * 行内「更多」菜单：按行状态与权限码折叠次要动作
 */
function buildRowMenuItems(row: Recordable<any>): MenuProps['items'] {
  const items: MenuProps['items'] = [];
  if (
    row.isPublish === PublishStatusEnum.Unpublished &&
    hasAccessByCodes(['workflow:definition:edit'])
  ) {
    items.push({
      key: 'edit',
      label: $t('pages.workflow.processDefinition.editInfo'),
    });
  }
  if (hasAccessByCodes(['workflow:definition:scope'])) {
    items.push({
      key: 'scope',
      label: $t('pages.workflow.category.startScope'),
    });
  }
  if (hasAccessByCodes(['workflow:definition:copy'])) {
    items.push({
      key: 'copy',
      label: $t('pages.workflow.processDefinition.copy'),
    });
  }
  if (hasAccessByCodes(['workflow:definition:export'])) {
    items.push({
      key: 'exportJson',
      label: $t('pages.workflow.processDefinition.exportJson'),
    });
  }
  if (hasAccessByCodes(['workflow:definition:remove'])) {
    items.push({
      danger: true,
      key: 'delete',
      label: $t('pages.workflow.processDefinition.deleteFlow'),
    });
  }
  return items;
}

function handleRowMenuClick(key: string, row: Recordable<any>) {
  switch (key) {
    case 'copy': {
      window.modal.confirm({
        title: $t('pages.common.tip'),
        content: $t('pages.workflow.processDefinition.copyConfirm', {
          name: row.flowName,
        }),
        onOk: async () => {
          await handleCopy(row);
        },
      });
      break;
    }
    case 'delete': {
      window.modal.confirm({
        title: $t('pages.common.tip'),
        content: $t('pages.common.deleteConfirm'),
        centered: true,
        okButtonProps: { danger: true },
        onOk: async () => {
          await handleDelete(row);
        },
      });
      break;
    }
    case 'edit': {
      handleEdit(row);
      break;
    }
    case 'exportJson': {
      handleExportJson(row);
      break;
    }
    case 'scope': {
      handleStartScope(row);
      break;
    }
  }
}

async function handleDelete(row: Recordable<any>) {
  await workflowDefinitionDelete(row.id);
  // 取消该行选中状态，避免 reserve 记录残留
  tableRef.value?.setCheckboxRow(row, false);
  await query();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: any) => row.id);
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: t('pages.common.deleteSelected', { count: ids.length }),
    onOk: async () => {
      await workflowDefinitionDelete(ids);
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}

const router = useRouter();
/**
 * 流程设计/预览：已发布定义进入只读预览，未发布进入设计器（由 design.vue 按 isPublish 判定）
 * @param row row
 */
function handleDesign(row: any) {
  router.push({
    path: '/workflow/design/index',
    query: { definitionId: row.id },
  });
}

// 与 flow_definition.activity_status 语义一致（1=激活/0=挂起）。
// 注意：与系统内其他「status」列（0=正常）方向相反，不是笔误，勿按其他模块口径修改。
const activeStatus = {
  Enable: 1,
  Disable: 0,
} as const;
/**
 * 激活/挂起流程
 * @param row row
 */
async function handleActive(row: any, checked: boolean) {
  const lastStatus = checked ? activeStatus.Enable : activeStatus.Disable;
  try {
    await workflowDefinitionActive(row.id, !!checked);
    await query();
  } catch (error) {
    row.activityStatus = lastStatus;
    if (error instanceof Error) {
      window.message.error(
        error.message ||
          $t('pages.workflow.processDefinition.statusUpdateFailed'),
      );
    }
  }
}

/**
 * 发布流程
 * @param row row
 */
async function handlePublish(row: any) {
  await workflowDefinitionPublish(row.id, {
    expectedRevision: String(row.designRevision),
  });
  await query();
}

/**
 * 复制流程
 * @param row row
 */
async function handleCopy(row: any) {
  await workflowDefinitionCopy(row.id);
  // 跳转到未发布流程tab
  currentStatus.value = 0;
  await reload();
}

const [ProcessDefinitionModal, modalApi] = useVbenModal({
  connectedComponent: processDefinitionModal,
});

/**
 * 新增流程（继承左侧选中分类，与导入弹窗行为一致）
 */
function handleAdd() {
  const selected = selectedCode.value[0];
  modalApi.setData({
    category: selected === undefined ? undefined : String(selected),
  });
  modalApi.open();
}

/**
 * 编辑流程
 */
function handleEdit(row: any) {
  modalApi.setData({ id: row.id });
  modalApi.open();
}

/**
 * 取消发布（已产生实例时后端拒绝并给出中文文案）
 * @param row row
 */
async function handleUnPublish(row: any) {
  await workflowDefinitionUnPublish(row.id, String(row.designRevision));
  await reload();
}

/**
 * 导出流程定义 JSON（后端 exportDef 返回 DefJson 文本，非 XML）
 * @param row row
 */
async function handleExportJson(row: any) {
  const hideLoading = window.message.loading(
    $t('pages.common.downloadLoading'),
    0,
  );
  try {
    const blob = await workflowDefinitionExport(row.id);
    downloadByData(blob, `${row.flowName}-${Date.now()}.json`);
  } catch (error) {
    if (error instanceof Error) {
      window.message.error(
        error.message || $t('pages.workflow.processDefinition.exportFailed'),
      );
    }
  } finally {
    hideLoading();
  }
}

const [ProcessDefinitionDeployModal, deployModalApi] = useVbenModal({
  connectedComponent: processDefinitionDeployModal,
});

const [StartScopeModal, startScopeModalApi] = useVbenModal({
  connectedComponent: StartScopeModalComponent,
});

const [CategoryModal, categoryModalApi] = useVbenModal({
  connectedComponent: categoryModal,
});

/** 分类增删改后：刷新树（保留选中与搜索词）并重查列表 */
async function refreshCategoryTree() {
  await categoryTreeRef.value?.refresh();
  await query();
}

function handleCategoryCreateRoot() {
  // 不传 parentId：由分类弹窗使用默认顶级分类
  categoryModalApi.setData({});
  categoryModalApi.open();
}

function handleCategoryCreateChild(parentId: string) {
  categoryModalApi.setData({ parentId });
  categoryModalApi.open();
}

function handleCategoryRename(id: string) {
  categoryModalApi.setData({ id });
  categoryModalApi.open();
}

function handleCategoryRemove(id: string, label: string) {
  window.modal.confirm({
    content: $t('pages.workflow.category.removeConfirm', { name: label }),
    okButtonProps: { danger: true },
    title: $t('pages.workflow.category.remove'),
    onOk: async () => {
      await categoryRemove(id);
      // 删的是当前筛选分类时，回到「全部」再刷新，避免选中已不存在的节点
      if (String(selectedCode.value[0] ?? '') === id) {
        selectedCode.value = [];
      }
      await query();
      await categoryTreeRef.value?.refresh();
    },
  });
}

function handleStartScope(row: Recordable<any>) {
  startScopeModalApi.setData({
    id: String(row.id),
    name: row.flowName,
    target: 'definition',
  });
  startScopeModalApi.open();
}

function handleCategoryStartScope(id: string, label: string) {
  startScopeModalApi.setData({
    id,
    name: label,
    target: 'category',
  });
  startScopeModalApi.open();
}

/**
 * 导入流程定义（JSON）；分类在弹窗内选择，页面已选分类仅作为默认值
 */
function handleImport() {
  // 分类主键是雪花 ID，保持字符串；Number() 会丢精度，导入时会落到错误分类
  const selectedCategory = selectedCode.value[0];
  deployModalApi.setData({
    category:
      selectedCategory === undefined || String(selectedCategory) === '0'
        ? undefined
        : String(selectedCategory),
  });
  deployModalApi.open();
}

async function handleImportSuccess() {
  // 跳转到未发布
  currentStatus.value = 0;
  await reload();
}

// 新增完成需要跳转到未发布
async function handleReload(type: 'add' | 'update', id?: string) {
  if (type === 'add') {
    currentStatus.value = 0;
    if (id) {
      router.push({
        path: '/workflow/design/index',
        query: { definitionId: id },
      });
      return;
    }
  }
  await reload();
}

function handleSearchSubmit(data: Record<string, any>) {
  currentSearchParams.value = data;
  reload(data);
}

function handleSearchReset() {
  currentSearchParams.value = {};
  selectedCode.value = [];
  reload();
}

function handleCategorySelect(keys: string[]) {
  selectedCode.value = keys;
  reload(currentSearchParams.value);
}

function getCheckedRows() {
  const table = tableRef.value;
  if (!table) {
    return [];
  }
  return [
    ...table.getCheckboxRecords(),
    ...table.getCheckboxReserveRecords(),
  ] as Recordable<any>[];
}

function syncCheckedRows() {
  checkedRows.value = getCheckedRows();
}
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :spinning="tableLoading"
      size="large"
      :delay="300"
    >
      <div class="flex h-full gap-3">
        <CategoryTree
          ref="categoryTreeRef"
          v-model:select-code="selectedCode"
          :actions="categoryActions"
          class="w-[260px]"
          @create-child="handleCategoryCreateChild"
          @create-root="handleCategoryCreateRoot"
          @reload="() => reload()"
          @remove="handleCategoryRemove"
          @rename="handleCategoryRename"
          @select="handleCategorySelect"
          @start-scope="handleCategoryStartScope"
        />
        <div class="flex flex-1 flex-col gap-3 overflow-hidden">
          <SearchForm
            ref="searchFormRef"
            :fields="[]"
            @submit="handleSearchSubmit"
            @reset="handleSearchReset"
          >
            <template #toolbar>
              <Space>
                <a-button
                  :icon="h(PlusOutlined)"
                  type="primary"
                  v-access:code="['workflow:definition:add']"
                  @click="handleAdd"
                >
                  {{ $t('pages.common.add') }}
                </a-button>
                <a-button
                  v-access:code="['workflow:definition:import']"
                  :icon="h(RocketOutlined)"
                  @click="handleImport"
                >
                  {{ $t('pages.workflow.processDefinition.import') }}
                </a-button>
                <a-button
                  :disabled="checkedRows.length === 0"
                  :icon="h(DeleteOutlined)"
                  danger
                  type="primary"
                  v-access:code="['workflow:definition:remove']"
                  @click="handleMultiDelete"
                >
                  {{ $t('pages.common.delete') }}
                </a-button>
              </Space>
            </template>
          </SearchForm>
          <div class="bg-card flex-1 overflow-hidden rounded-lg">
            <VxeGrid
              ref="tableRef"
              class="pt-0 pb-2"
              v-bind="gridOptions"
              v-on="gridEvents"
            >
              <template #toolbar-left>
                <RadioGroup
                  v-model:value="currentStatus"
                  :options="statusOptions"
                  button-style="solid"
                  option-type="button"
                  @change="handleStatusChange"
                />
              </template>
              <template #activityStatus="{ row }">
                <ApiSwitch
                  v-if="hasAccessByCodes(['workflow:definition:active'])"
                  :value="row.activityStatus === activeStatus.Enable"
                  :checked-children="
                    $t('pages.workflow.processDefinition.active')
                  "
                  :un-checked-children="
                    $t('pages.workflow.processDefinition.suspend')
                  "
                  :api="(checked) => handleActive(row, Boolean(checked))"
                  @reload="() => query()"
                />
                <span v-else>
                  {{
                    row.activityStatus === activeStatus.Enable
                      ? $t('pages.workflow.processDefinition.active')
                      : $t('pages.workflow.processDefinition.suspend')
                  }}
                </span>
              </template>
              <template #action="{ row }">
                <!--
                  行内动作统一用 v-if + hasAccessByCodes（而非 v-access 指令）：
                  v-access 在 mounted 时 el.remove()，若落在 Popconfirm 的子元素上会留下空 trigger。
                -->
                <div class="flex items-center gap-1 whitespace-nowrap">
                  <a-button
                    v-if="hasAccessByCodes(['workflow:definition:edit'])"
                    size="small"
                    type="link"
                    @click="handleDesign(row)"
                  >
                    {{
                      $t(
                        row.isPublish
                          ? 'pages.workflow.processDefinition.viewFlow'
                          : 'pages.workflow.processDefinition.designFlow',
                      )
                    }}
                  </a-button>
                  <Popconfirm
                    v-if="
                      !row.isPublish &&
                      hasAccessByCodes(['workflow:definition:publish'])
                    "
                    :title="
                      $t('pages.workflow.processDefinition.publishConfirm', {
                        name: row.flowName,
                      })
                    "
                    placement="left"
                    @confirm="handlePublish(row)"
                  >
                    <a-button size="small" type="link">
                      {{ $t('pages.workflow.processDefinition.publish') }}
                    </a-button>
                  </Popconfirm>
                  <Popconfirm
                    v-else-if="
                      row.isPublish &&
                      hasAccessByCodes(['workflow:definition:publish'])
                    "
                    :title="
                      $t('pages.workflow.processDefinition.unpublishConfirm', {
                        name: row.flowName,
                      })
                    "
                    placement="left"
                    @confirm="handleUnPublish(row)"
                  >
                    <a-button size="small" type="link">
                      {{ $t('pages.workflow.processDefinition.unpublish') }}
                    </a-button>
                  </Popconfirm>
                  <Dropdown
                    v-if="buildRowMenuItems(row)?.length"
                    :get-popup-container="getBodyPopupContainer"
                    placement="bottomRight"
                    :menu="{
                      items: buildRowMenuItems(row),
                      onClick: (info) =>
                        handleRowMenuClick(String(info.key), row),
                    }"
                  >
                    <a-button size="small" type="link">
                      {{ $t('pages.common.more') }}
                    </a-button>
                  </Dropdown>
                </div>
              </template>
              <template #loading>
                <Spin :spinning="true" size="large" />
              </template>
            </VxeGrid>
          </div>
        </div>
      </div>
    </Spin>
    <ProcessDefinitionModal @reload="handleReload" />
    <ProcessDefinitionDeployModal @reload="handleImportSuccess" />
    <StartScopeModal @reload="() => query()" />
    <CategoryModal @reload="refreshCategoryTree" />
  </Page>
</template>
