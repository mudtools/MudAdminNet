<!--
单据数据：按业务表单查看单据（动态列由表单字段派生，状态由实例派生）
- 数据权限与参与人校验在后端完成，此处只做只读展示
- 动态列来自 /workflow/form/{id}/fields，按 formId 缓存，切换表单重建列
-->
<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type {
  FlowFormDataQueryBo,
  FlowFormDataVo,
} from '@/api/workflow/form-data/model';
import type { FlowFormFieldVo, FlowFormVo } from '@/api/workflow/form/model';
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { VxeGridInstance, VxeGridProps } from 'vxe-table';

import { computed, onMounted, ref } from 'vue';

import { flowFormFields, flowFormPublished } from '@/api/workflow/form';
import { flowFormDataExport, flowFormDataList } from '@/api/workflow/form-data';
import { Page, useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import { DictTag } from '@/components/dict';
import { SearchForm } from '@/components/table';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { DictEnum } from '@/constants';
import { dateCell, toDayRangeParam } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBlobExport } from '@/utils/file/export';
import { CopyComponent } from '@/views/workflow/components';
import { Space } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import dataDetailModal from './data-detail-modal.vue';

const { hasAccessByCodes } = useAccess();

const statusOptions = getDictOptions(DictEnum.WF_BUSINESS_STATUS);

const [DataDetailModal, dataDetailModalApi] = useVbenModal({
  connectedComponent: dataDetailModal,
});

/* ---------------- 搜索区 ---------------- */
const searchFormRef = ref<SearchFormInstance>();

const publishedForms = ref<FlowFormVo[]>([]);
const formOptions = computed(() =>
  publishedForms.value.map((item) => ({
    label: item.formName || item.formCode || String(item.id),
    value: item.id,
  })),
);

const searchFields = computed<SearchField[]>(() => [
  {
    alwaysVisible: true,
    label: '业务表单',
    name: 'formId',
    options: formOptions.value,
    type: 'select',
  },
  { label: '业务单号', name: 'businessId' },
  { label: '业务标题', name: 'businessTitle' },
  {
    label: '流程状态',
    name: 'status',
    options: statusOptions,
    type: 'select',
  },
  { label: '提交人', name: 'createByIds', type: 'slot' },
  { label: '提交时间', name: 'createTimeRange', type: 'dateRange' },
]);

/* ---------------- 表格 ---------------- */
/** 提交人选择（CopyComponent 需要 User[] 回显，查询只取 userId） */
const submitterUsers = ref<User[]>([]);

/** 列表与导出共用查询参数：时间区间取当日范围，提交人取选中 userId */
function buildQuery(values: Record<string, any>): FlowFormDataQueryBo {
  const { beginTime, endTime } = toDayRangeParam(values.createTimeRange);
  const createByIds = submitterUsers.value.map((user) => user.userId);
  return {
    beginTime,
    businessId: values.businessId || undefined,
    businessTitle: values.businessTitle || undefined,
    createByIds: createByIds.length > 0 ? createByIds : undefined,
    endTime,
    keyword: values.keyword || undefined,
    status: values.status || undefined,
  };
}

/** 子表单数组按行收集路径值（与后端导出同口径），多值用顿号连接 */
function readPath(source: unknown, path: string): unknown {
  const values: unknown[] = [];
  collectPath(source, path.split('.'), 0, values);
  if (values.length === 0) {
    return undefined;
  }
  if (values.length === 1) {
    return values[0];
  }
  return values.map((value) => formatCell(value)).join('、');
}

function collectPath(
  value: unknown,
  segments: string[],
  index: number,
  out: unknown[],
): void {
  if (index >= segments.length) {
    out.push(value);
    return;
  }
  if (Array.isArray(value)) {
    value.forEach((item) => collectPath(item, segments, index, out));
    return;
  }
  const key = segments[index];
  if (key !== undefined && value && typeof value === 'object') {
    collectPath((value as Record<string, any>)[key], segments, index + 1, out);
  }
}

function formatCell(value: unknown): string {
  if (value === null || value === undefined || value === '') {
    return '-';
  }
  if (Array.isArray(value)) {
    return value.length === 0 ? '-' : value.map(formatCell).join('、');
  }
  if (typeof value === 'boolean') {
    return value ? '是' : '否';
  }
  if (typeof value === 'object') {
    // 附件引用（{ossId,name,url}）按文件名展示，与后端导出同口径
    const name = (value as Record<string, unknown>).name;
    return typeof name === 'string' && name ? name : JSON.stringify(value);
  }
  return String(value);
}

function buildColumns(fields: FlowFormFieldVo[]): VxeGridProps['columns'] {
  return [
    { field: 'businessId', minWidth: 180, title: '业务单号' },
    { field: 'businessTitle', minWidth: 160, title: '业务标题' },
    ...fields
      .filter((field) => field.path || field.field)
      .map((field) => {
        const path = field.path || field.field || '';
        return {
          field: `data_${path}`,
          formatter: ({ row }: { row: FlowFormDataVo }) =>
            formatCell(readPath(row.data, path)),
          minWidth: 120,
          title: field.title || field.field || path,
        };
      }),
    { field: 'createByName', title: '申请人', width: 110 },
    {
      field: 'status',
      slots: { default: 'status' },
      title: '流程状态',
      width: 110,
    },
    { field: 'nodeName', title: '当前节点', width: 130 },
    { field: 'createTime', formatter: dateCell, title: '提交时间', width: 180 },
    {
      field: 'action',
      fixed: 'right',
      resizable: false,
      slots: { default: 'action' },
      title: '操作',
      width: 90,
    },
  ];
}

const gridOptions = withDefaultVxeGridOptions<FlowFormDataVo>({
  columns: buildColumns([]),
  height: 'auto',
  id: 'workflow-form-data-index',
  pagerConfig: {},
  proxyConfig: {
    showLoading: false,
    ajax: {
      query: async ({ page }, formValues) => {
        const values = await resolveQueryFormValues(searchFormRef, formValues);
        const formId = Number(values.formId) || 0;
        if (!formId) {
          return { rows: [], total: 0 };
        }
        await ensureColumns(formId);
        const params: FlowFormDataQueryBo & {
          pageNum: number;
          pageSize: number;
        } = {
          ...buildQuery(values),
          pageNum: page.currentPage,
          pageSize: page.pageSize,
        };
        return await flowFormDataList(formId, params);
      },
    },
  },
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
});

const tableRef = ref<VxeGridInstance<FlowFormDataVo>>();
const { query, reload } = useTableQuery(searchFormRef, tableRef);

const { exportBlob, exportLoading, buildExportFileName } =
  useBlobExport(flowFormDataExport);

async function handleExport() {
  const values = searchFormRef.value?.getValues() ?? {};
  const formId = Number(values.formId) || 0;
  if (!formId) {
    window.message.warning('请先选择业务表单');
    return;
  }
  exportBlob({
    data: { ...buildQuery(values), formId },
    fileName: buildExportFileName('单据数据'),
  });
}

const emptyText = computed(() =>
  publishedForms.value.length === 0
    ? '暂无已发布表单，请先在「表单库」发布表单后查看单据'
    : '暂无单据数据',
);

/* 字段元数据按表单缓存；切换表单时重建动态列（令牌防并发覆盖） */
const fieldCache = new Map<number, FlowFormFieldVo[]>();
let columnsFormId: null | number = null;
let columnsToken = 0;

async function ensureColumns(formId: number) {
  if (columnsFormId === formId) {
    return;
  }
  const token = ++columnsToken;
  let fields = fieldCache.get(formId);
  if (!fields) {
    fields = await flowFormFields(formId);
    fieldCache.set(formId, fields);
  }
  if (token !== columnsToken) {
    return;
  }
  gridOptions.columns = buildColumns(fields);
  columnsFormId = formId;
}

function handleSubmit(values: Record<string, any>) {
  reload(values);
}

function handleReset() {
  submitterUsers.value = [];
  reload();
}

function openDetail(row: FlowFormDataVo) {
  dataDetailModalApi.setData({ businessId: row.businessId, dataId: row.id });
  dataDetailModalApi.open();
}

onMounted(async () => {
  publishedForms.value = await flowFormPublished();
  const first = publishedForms.value[0];
  if (!first) {
    return;
  }
  searchFormRef.value?.setValues({ formId: first.id });
  await reload({ formId: first.id });
});
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full flex-col gap-4">
      <SearchForm
        ref="searchFormRef"
        :fields="searchFields"
        @reset="handleReset"
        @submit="handleSubmit"
      >
        <template #toolbar>
          <Space>
            <a-button
              v-access:code="['workflow:form:data:export']"
              :loading="exportLoading"
              @click="handleExport"
            >
              导出
            </a-button>
            <a-button @click="query">刷新</a-button>
          </Space>
        </template>
        <template #field-createByIds>
          <CopyComponent v-model:user-list="submitterUsers" />
        </template>
      </SearchForm>
      <div class="bg-card flex-1 overflow-hidden rounded-lg">
        <VxeGrid ref="tableRef" class="p-2 pt-0" v-bind="gridOptions">
          <template #toolbar-left>
            <div class="text-[16px] font-medium">单据列表</div>
          </template>
          <template #emptyText>
            <div class="py-8 text-center text-sm text-gray-400">
              {{ emptyText }}
            </div>
          </template>
          <template #status="{ row }">
            <DictTag :dicts="statusOptions" :value="row.status" />
          </template>
          <template #action="{ row }">
            <Space>
              <a-button
                v-if="hasAccessByCodes(['workflow:form:data:query'])"
                size="small"
                type="link"
                @click="openDetail(row)"
              >
                详情
              </a-button>
            </Space>
          </template>
        </VxeGrid>
      </div>
    </div>
    <DataDetailModal />
  </Page>
</template>
