<script setup lang="ts">
import type { Recordable } from '@/types';
import type { RadioChangeEvent } from 'antdv-next';
import type { VxeGridInstance, VxeGridListeners } from 'vxe-table';

import { computed, h, ref, useTemplateRef } from 'vue';

import {
  deleteByInstanceIds,
  deleteHisByInstanceIds,
  instanceExport,
  pageByFinish,
  pageByRunning,
  workflowInstanceActive,
} from '@/api/workflow/instance';
import { ExportButton, Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { $t } from '@/locales';
import CategoryTree from '@/views/workflow/processDefinition/category-tree.vue';
import { DeleteOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Popconfirm, RadioGroup, Space, Spin } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { flowInfoModal } from '../components';
import formDataDetailModal from '../components/form-data-detail-modal.vue';
import { columns } from './data';
import instanceInvalidModal from './instance-invalid-modal.vue';
import instanceMigrateModal from './instance-migrate-modal.vue';
import instanceReviveModal from './instance-revive-modal.vue';
import instanceVariableModal from './instance-variable-modal.vue';
import ProcessInstanceSearchForm from './process-instance-search.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const searchFormRef = ref<InstanceType<typeof ProcessInstanceSearchForm>>();

/** 行内动作按权限码显隐（与后端 [RequirePermission] 一一对应） */
const { hasAccessByCodes } = useAccess();

// 左边分类用
const selectedCode = ref<number[] | string[]>([]);

// 缓存最近一次搜索参数，分类树切换时重新查询用
const currentSearchParams = ref<Record<string, any>>({});

const typeOptions = computed(() => [
  {
    label: t('pages.workflow.processInstance.running'),
    value: 'process_running',
  },
  {
    label: t('pages.workflow.processInstance.completed'),
    value: 'process_completed',
  },
]);
let currentTypeApi = pageByRunning;
const currentType = ref('process_running');
async function handleTypeChange(e: RadioChangeEvent) {
  const { value } = e.target;
  switch (value) {
    case 'process_completed': {
      currentTypeApi = pageByFinish;
      break;
    }
    case 'process_running': {
      currentTypeApi = pageByRunning;
      break;
    }
  }

  // 切换运行中/已完成时清空选择，避免批量删除跨状态命中
  tableRef.value?.clearCheckboxRow();
  tableRef.value?.clearCheckboxReserve();
  checkedRows.value = [];
  await reload();
}

/** 导出当前筛选结果：分类/表单/文本条件与页面一致，type 决定运行中或已完成 */
async function buildExportParams() {
  const values: Record<string, any> = {
    ...(searchFormRef.value?.getValues() ?? {}),
    type: currentType.value,
  };
  if (selectedCode.value.length === 1) {
    values.category = selectedCode.value[0];
  }
  return values;
}

const tableLoading = ref(false);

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

          return await currentTypeApi({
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
    height: 66,
  },
  rowConfig: {
    keyField: 'id',
  },
  id: 'workflow-instance-index',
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

const [InstanceInvalidModal, instanceInvalidModalApi] = useVbenModal({
  connectedComponent: instanceInvalidModal,
});
async function handleInvalid(row: Recordable<any>) {
  instanceInvalidModalApi.setData({ id: row.id });
  instanceInvalidModalApi.open();
}

async function handleDelete(row: Recordable<any>) {
  await deleteByInstanceIds(row.id);
  await query();
}

async function handleDeleteHistory(row: Recordable<any>) {
  await deleteHisByInstanceIds(row.id);
  await query();
}

/** 挂起/恢复实例（activityStatus：1=激活 0=挂起，与 flow_instance.activity_status 一致） */
async function handleActive(row: Recordable<any>) {
  await workflowInstanceActive(row.id, row.activityStatus !== 1);
  await query();
}

/** 复活已结束实例：按指定审批节点重建待办（与挂起/恢复共用 active 权限） */
const [InstanceReviveModal, instanceReviveModalApi] = useVbenModal({
  connectedComponent: instanceReviveModal,
});
function handleRevive(row: Recordable<any>) {
  instanceReviveModalApi.setData({ id: row.id });
  instanceReviveModalApi.open();
}

/** 迁移在途实例到同一流程编码的另一个已发布版本 */
const [InstanceMigrateModal, instanceMigrateModalApi] = useVbenModal({
  connectedComponent: instanceMigrateModal,
});
function handleMigrate(row: Recordable<any>) {
  instanceMigrateModalApi.setData({ id: row.id });
  instanceMigrateModalApi.open();
}

function handleMultiDelete() {
  const rows = getCheckedRows();
  const ids = rows.map((row: any) => row.id);
  const history = currentType.value === 'process_completed';
  window.modal.confirm({
    title: t('pages.common.tip'),
    okType: 'danger',
    content: history
      ? t('pages.workflow.processInstance.deleteHistoryConfirm', {
          count: ids.length,
        })
      : t('pages.workflow.processInstance.deleteConfirm', {
          count: ids.length,
        }),
    onOk: async () => {
      if (history) {
        await deleteHisByInstanceIds(ids);
      } else {
        await deleteByInstanceIds(ids);
      }
      // 清除所有选中状态，避免 reserve 记录残留
      tableRef.value?.clearCheckboxRow();
      tableRef.value?.clearCheckboxReserve();
      await query();
    },
  });
}
const [InstanceVariableModal, instanceVariableModalApi] = useVbenModal({
  connectedComponent: instanceVariableModal,
});
function handleVariable(row: Recordable<any>) {
  instanceVariableModalApi.setData({ instanceId: row.id });
  instanceVariableModalApi.open();
}

const [FlowInfoModal, flowInfoModalApi] = useVbenModal({
  connectedComponent: flowInfoModal,
});
function handleInfo(row: any) {
  flowInfoModalApi.setData({ businessId: row.businessId });
  flowInfoModalApi.open();
}

const [InstanceDetailModal, instanceDetailModalApi] = useVbenModal({
  connectedComponent: formDataDetailModal,
});
function handleDetail(row: Recordable<any>) {
  instanceDetailModalApi.setData({
    businessId: row.businessId,
    title: row.businessTitle || row.flowName,
  });
  instanceDetailModalApi.open();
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
          v-model:select-code="selectedCode"
          class="w-[260px]"
          @reload="() => reload()"
          @select="handleCategorySelect"
        />
        <div class="flex flex-1 flex-col gap-3 overflow-hidden">
          <ProcessInstanceSearchForm
            ref="searchFormRef"
            @submit="handleSearchSubmit"
            @reset="handleSearchReset"
          >
            <template #toolbar>
              <Space>
                <ExportButton
                  :api="instanceExport"
                  :file-name="$t('pages.workflow.processInstance.exportName')"
                  :permission="['workflow:instance:export']"
                  :params="buildExportParams"
                />
                <a-button
                  :disabled="checkedRows.length === 0"
                  :icon="h(DeleteOutlined)"
                  danger
                  type="primary"
                  v-access:code="['workflow:instance:remove']"
                  @click="handleMultiDelete"
                >
                  {{ $t('pages.common.delete') }}
                </a-button>
              </Space>
            </template>
          </ProcessInstanceSearchForm>
          <div class="bg-card flex-1 overflow-hidden rounded-lg">
            <VxeGrid
              ref="tableRef"
              class="pt-0 pb-2"
              v-bind="gridOptions"
              v-on="gridEvents"
            >
              <template #toolbar-left>
                <RadioGroup
                  v-model:value="currentType"
                  :options="typeOptions"
                  button-style="solid"
                  option-type="button"
                  @change="handleTypeChange"
                />
              </template>
              <template #action="{ row }">
                <div class="flex flex-col">
                  <div v-if="currentType === 'process_running'">
                    <a-button
                      v-if="hasAccessByCodes(['workflow:instance:invalid'])"
                      danger
                      size="small"
                      type="link"
                      @click.stop="handleInvalid(row)"
                    >
                      {{ $t('pages.workflow.processInstance.invalid') }}
                    </a-button>
                    <Popconfirm
                      v-if="hasAccessByCodes(['workflow:instance:remove'])"
                      placement="left"
                      :title="$t('pages.common.deleteConfirm')"
                      @confirm="handleDelete(row)"
                    >
                      <a-button danger size="small" type="link" @click.stop="">
                        {{ $t('pages.workflow.processInstance.deleteFlow') }}
                      </a-button>
                    </Popconfirm>
                    <Popconfirm
                      v-if="hasAccessByCodes(['workflow:instance:active'])"
                      :title="
                        row.activityStatus === 1
                          ? $t('pages.workflow.processInstance.suspendConfirm')
                          : $t('pages.workflow.processInstance.resumeConfirm')
                      "
                      placement="left"
                      @confirm="handleActive(row)"
                    >
                      <a-button size="small" type="link" @click.stop="">
                        {{
                          $t(
                            row.activityStatus === 1
                              ? 'pages.workflow.processInstance.suspend'
                              : 'pages.workflow.processInstance.resume',
                          )
                        }}
                      </a-button>
                    </Popconfirm>
                    <a-button
                      v-if="hasAccessByCodes(['workflow:instance:intervene'])"
                      size="small"
                      type="link"
                      @click.stop="handleMigrate(row)"
                    >
                      {{ $t('pages.workflow.processInstance.migrate') }}
                    </a-button>
                  </div>
                  <div v-if="currentType === 'process_completed'">
                    <a-button
                      v-if="hasAccessByCodes(['workflow:instance:active'])"
                      size="small"
                      type="link"
                      @click.stop="handleRevive(row)"
                    >
                      {{ $t('pages.workflow.processInstance.revive') }}
                    </a-button>
                    <Popconfirm
                      v-if="hasAccessByCodes(['workflow:instance:remove'])"
                      placement="left"
                      :title="
                        $t(
                          'pages.workflow.processInstance.deleteHistoryRowConfirm',
                        )
                      "
                      @confirm="handleDeleteHistory(row)"
                    >
                      <a-button danger size="small" type="link" @click.stop="">
                        {{ $t('pages.workflow.processInstance.deleteHistory') }}
                      </a-button>
                    </Popconfirm>
                  </div>
                  <div>
                    <a-button
                      v-if="hasAccessByCodes(['workflow:instance:query'])"
                      size="small"
                      type="link"
                      @click.stop="handleDetail(row)"
                    >
                      {{ $t('pages.workflow.processInstance.detail') }}
                    </a-button>
                    <a-button
                      v-if="hasAccessByCodes(['workflow:instance:query'])"
                      size="small"
                      type="link"
                      @click.stop="handleInfo(row)"
                    >
                      {{ $t('pages.workflow.processInstance.preview') }}
                    </a-button>
                    <a-button
                      v-if="
                        hasAccessByCodes(['workflow:instance:variableQuery'])
                      "
                      size="small"
                      type="link"
                      @click.stop="handleVariable(row)"
                    >
                      {{ $t('pages.workflow.processInstance.variables') }}
                    </a-button>
                  </div>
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
    <InstanceInvalidModal @reload="() => reload()" />
    <InstanceReviveModal @reload="() => reload()" />
    <InstanceMigrateModal @reload="() => reload()" />
    <InstanceVariableModal />
    <InstanceDetailModal />
    <FlowInfoModal />
  </Page>
</template>
