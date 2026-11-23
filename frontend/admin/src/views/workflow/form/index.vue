<!-- 表单库：内置表单的草稿/发布/失效/复制/删除与设计入口 -->
<script setup lang="ts">
import type { FlowFormBo, FlowFormVo } from '@/api/workflow/form/model';
import type { VxeGridInstance } from 'vxe-table';

import { h, reactive, ref, useTemplateRef } from 'vue';
import { useRouter } from 'vue-router';

import {
  flowFormAdd,
  flowFormCopy,
  flowFormInvalid,
  flowFormList,
  flowFormPublish,
  flowFormRemove,
  flowFormUpdate,
} from '@/api/workflow/form';
import { Page } from '@/components';
import { useAccess } from '@/components/access';
import {
  resolveQueryFormValues,
  useTableQuery,
  withDefaultVxeGridOptions,
} from '@/components/vxe-table';
import { PlusOutlined } from '@antdv-next/icons';
import {
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Modal,
  Popconfirm,
  Select,
  Space,
  Spin,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns, formTypeOptions } from './data';
import FormSearch from './form-search.vue';

const router = useRouter();
const { hasAccessByCodes } = useAccess();

const searchFormRef = ref<InstanceType<typeof FormSearch>>();
const tableLoading = ref(false);

const gridOptions = withDefaultVxeGridOptions<FlowFormVo>({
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
          return await flowFormList({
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
  rowConfig: {
    keyField: 'id',
  },
  toolbarConfig: {
    slots: {
      buttons: 'toolbar-left',
    },
  },
  id: 'workflow-form-index',
});

const tableRef = useTemplateRef<VxeGridInstance<FlowFormVo>>('tableRef');
const { query, reload } = useTableQuery(searchFormRef, tableRef);

function handleSearchSubmit(data: Record<string, any>) {
  reload(data);
}

function handleSearchReset() {
  reload();
}

/* ---------------- 新增 / 编辑 ---------------- */
const modalOpen = ref(false);
const saving = ref(false);
const editingId = ref<null | number>(null);
const formModel = reactive<FlowFormBo>({
  formCode: '',
  formName: '',
  formType: 0,
  formPath: '',
  ext: '',
});

function openCreate() {
  editingId.value = null;
  Object.assign(formModel, {
    formCode: '',
    formName: '',
    formType: 0,
    formPath: '',
    ext: '',
  });
  modalOpen.value = true;
}

function openEdit(row: FlowFormVo) {
  editingId.value = row.id;
  Object.assign(formModel, {
    formCode: row.formCode,
    formName: row.formName,
    formType: row.formType,
    formPath: row.formPath ?? '',
    ext: row.ext ?? '',
  });
  modalOpen.value = true;
}

async function submit() {
  saving.value = true;
  try {
    if (editingId.value) {
      await flowFormUpdate({ ...formModel, id: editingId.value });
    } else {
      await flowFormAdd({ ...formModel });
    }
    message.success('保存成功');
    modalOpen.value = false;
    await query();
  } finally {
    saving.value = false;
  }
}

/* ---------------- 行内动作 ---------------- */
function openDesign(row: FlowFormVo, readonly = false) {
  router.push({
    path: '/workflow/formDesign/index',
    query: { id: row.id, readonly: readonly ? '1' : '0' },
  });
}

async function handlePublish(row: FlowFormVo) {
  await flowFormPublish(row.id);
  message.success('发布成功');
  await query();
}

async function handleInvalid(row: FlowFormVo) {
  await flowFormInvalid(row.id);
  message.success('已失效');
  await query();
}

async function handleCopy(row: FlowFormVo) {
  await flowFormCopy(row.id);
  message.success('已复制为新版本草稿');
  await query();
}

async function handleDelete(row: FlowFormVo) {
  await flowFormRemove([row.id]);
  message.success('删除成功');
  await query();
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
      <div class="flex h-full flex-col gap-3">
        <FormSearch
          ref="searchFormRef"
          @submit="handleSearchSubmit"
          @reset="handleSearchReset"
        >
          <template #toolbar>
            <Space>
              <a-button
                v-access:code="['workflow:form:add']"
                :icon="h(PlusOutlined)"
                type="primary"
                @click="openCreate"
              >
                新建表单
              </a-button>
            </Space>
          </template>
        </FormSearch>
        <div class="bg-card flex-1 overflow-hidden rounded-lg">
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">表单列表</div>
            </template>
            <template #action="{ row }">
              <Space>
                <a-button
                  size="small"
                  type="link"
                  @click="openDesign(row, row.isPublish !== 0)"
                >
                  {{ row.isPublish === 0 ? '设计' : '查看' }}
                </a-button>
                <template v-if="row.isPublish === 0">
                  <a-button
                    v-if="hasAccessByCodes(['workflow:form:edit'])"
                    size="small"
                    type="link"
                    @click="openEdit(row)"
                  >
                    编辑
                  </a-button>
                  <Popconfirm
                    v-if="hasAccessByCodes(['workflow:form:publish'])"
                    placement="left"
                    title="确认发布该表单？"
                    @confirm="handlePublish(row)"
                  >
                    <a-button size="small" type="link">发布</a-button>
                  </Popconfirm>
                  <Popconfirm
                    v-if="hasAccessByCodes(['workflow:form:remove'])"
                    placement="left"
                    title="确认删除该草稿？"
                    @confirm="handleDelete(row)"
                  >
                    <a-button danger size="small" type="link">删除</a-button>
                  </Popconfirm>
                </template>
                <Popconfirm
                  v-else-if="
                    row.isPublish === 1 &&
                    hasAccessByCodes(['workflow:form:publish'])
                  "
                  placement="left"
                  title="被流程引用的表单不能失效，确认操作？"
                  @confirm="handleInvalid(row)"
                >
                  <a-button size="small" type="link">失效</a-button>
                </Popconfirm>
                <a-button
                  v-if="hasAccessByCodes(['workflow:form:copy'])"
                  size="small"
                  type="link"
                  @click="handleCopy(row)"
                >
                  复制
                </a-button>
              </Space>
            </template>
            <template #loading>
              <Spin :spinning="true" size="large" />
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>

    <Modal
      v-model:open="modalOpen"
      :title="editingId ? '编辑表单' : '新建表单'"
      :confirm-loading="saving"
      destroy-on-close
      @ok="submit"
    >
      <Form :model="formModel" :label-col="{ span: 6 }">
        <FormItem label="表单编码" required>
          <Input
            v-model:value="formModel.formCode"
            :disabled="!!editingId"
            placeholder="字母开头，字母/数字/下划线"
          />
        </FormItem>
        <FormItem label="表单名称" required>
          <Input
            v-model:value="formModel.formName"
            placeholder="请输入表单名称"
          />
        </FormItem>
        <FormItem label="表单类型" required>
          <Select
            v-model:value="formModel.formType"
            :options="formTypeOptions"
          />
        </FormItem>
        <FormItem v-if="formModel.formType === 1" label="外挂路径" required>
          <Input
            v-model:value="formModel.formPath"
            placeholder="/workflow/xxx"
          />
        </FormItem>
        <FormItem label="扩展">
          <Input v-model:value="formModel.ext" placeholder="可选" />
        </FormItem>
        <FormItem v-if="!editingId" label="初始版本">
          <InputNumber
            v-model:value="(formModel as any).version"
            placeholder="默认 v1"
          />
        </FormItem>
      </Form>
    </Modal>
  </Page>
</template>
