<!-- 表单库：内置表单的草稿/发布/失效/复制/删除与设计入口 -->
<script setup lang="ts">
import type {
  FlowFormBo,
  FlowFormCategoryTreeVo,
  FlowFormVo,
} from '@/api/workflow/form/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';
import type { VxeGridInstance } from 'vxe-table';

import { h, reactive, ref, useTemplateRef, watch } from 'vue';
import { useRouter } from 'vue-router';

import {
  flowFormAdd,
  flowFormCategoryTree,
  flowFormCopy,
  flowFormInvalid,
  flowFormList,
  flowFormPublish,
  flowFormReferences,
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
  message,
  Modal,
  Popconfirm,
  Select,
  Space,
  Spin,
  TreeSelect,
} from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import CategoryTree from './category-tree.vue';
import { columns, formTypeOptions } from './data';
import FormSearch from './form-search.vue';

const router = useRouter();
const { hasAccessByCodes } = useAccess();

const searchFormRef = ref<InstanceType<typeof FormSearch>>();
const tableLoading = ref(false);
/** 左侧分类树当前筛选（undefined 为全部，后端含后代分类） */
const selectedCategoryId = ref<string>();
/** 分类选择器数据（新建/编辑弹窗与左侧树共用同一来源，弹窗打开时刷新） */
const categoryOptions = ref<FlowFormCategoryTreeVo[]>([]);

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
            categoryId: selectedCategoryId.value,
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

function handleCategorySelect(categoryId?: string) {
  selectedCategoryId.value = categoryId;
  reload();
}

/* ---------------- 新增 / 编辑 ---------------- */
const modalOpen = ref(false);
const saving = ref(false);
const editingId = ref<null | string>(null);
const formRef = ref<FormInstance>();
/** 与服务端 FlowForm 基础信息不变量同口径：编码字母开头、名称/路径长度上限。 */
const rules: AntdFormRules<FlowFormBo> = {
  formCode: [
    { required: true, message: '表单编码不能为空', trigger: 'blur' },
    {
      pattern: /^[A-Za-z][A-Za-z0-9_]{0,39}$/,
      message: '编码需字母开头，仅含字母、数字、下划线，最长 40 位',
      trigger: 'blur',
    },
  ],
  formName: [
    { required: true, message: '表单名称不能为空', trigger: 'blur' },
    { max: 100, message: '表单名称不能超过 100 个字符', trigger: 'blur' },
  ],
  formPath: [
    { required: true, message: '业务表单路由不能为空', trigger: 'blur' },
    { max: 100, message: '表单路由不能超过 100 个字符', trigger: 'blur' },
  ],
};
const formModel = reactive<FlowFormBo>({
  formCode: '',
  formName: '',
  formType: 0,
  formPath: '',
  ext: '',
  categoryId: null,
});

async function loadCategoryOptions() {
  categoryOptions.value = await flowFormCategoryTree();
}

async function openCreate() {
  editingId.value = null;
  Object.assign(formModel, {
    formCode: '',
    formName: '',
    formType: 0,
    formPath: '',
    ext: '',
    categoryId: selectedCategoryId.value ?? null,
  });
  modalOpen.value = true;
  await loadCategoryOptions();
}

async function openEdit(row: FlowFormVo) {
  editingId.value = row.id;
  Object.assign(formModel, {
    formCode: row.formCode,
    formName: row.formName,
    formType: row.formType,
    formPath: row.formPath ?? '',
    ext: row.ext ?? '',
    categoryId: row.categoryId ?? null,
  });
  modalOpen.value = true;
  await loadCategoryOptions();
}

watch(
  () => formModel.formType,
  (type) => {
    if (type !== 1) formModel.formPath = '';
  },
);

async function submit() {
  if (saving.value) return;
  try {
    await formRef.value?.validate();
  } catch {
    return;
  }
  saving.value = true;
  try {
    if (editingId.value) {
      await flowFormUpdate({ ...formModel, id: editingId.value });
    } else {
      await flowFormAdd({ ...formModel });
    }
    modalOpen.value = false;
    message.success('保存成功');
    await query();
  } catch {
    // 业务错误由 runtime.http 统一提示，这里只保持弹窗便于修改
  } finally {
    saving.value = false;
  }
}

/* ---------------- 行内动作 ---------------- */
function openDetail(row: FlowFormVo) {
  router.push({ path: '/workflow/formDetail/index', query: { id: row.id } });
}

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

function describeReferences(
  references: Awaited<ReturnType<typeof flowFormReferences>>,
) {
  const definitions = references.definitions
    .map((item) => {
      const nodes = item.nodeCodes?.length
        ? `，节点 ${item.nodeCodes.join('/')}`
        : '';
      return `${item.flowName ?? item.flowCode ?? item.definitionId}（${item.version ?? '-'}${nodes}）`;
    })
    .join('；');
  return [
    definitions || '无流程定义引用',
    `引用实例：${references.instanceCount} 条`,
  ].join('\n');
}

async function handleInvalid(row: FlowFormVo) {
  // 与后端 Has* 同口径：先拉清单，再决定是否允许失效
  const references = await flowFormReferences(row.id);
  if (references.hasPublishedReference || references.hasInstanceReference) {
    Modal.warning({
      title: '表单被引用，不能失效',
      content: `引用清单：${describeReferences(references)}。请先解除流程绑定或复制新版本。`,
      width: 560,
    });
    return;
  }
  Modal.confirm({
    title: '确认失效该表单？',
    content: `失效后不可再用于新流程发起，历史实例仍可查看。引用清单：${describeReferences(references)}`,
    width: 560,
    okButtonProps: { danger: true },
    onOk: async () => {
      await flowFormInvalid(row.id);
      message.success('已失效');
      await query();
    },
  });
}

async function handleCopy(row: FlowFormVo) {
  await flowFormCopy(row.id);
  message.success('已复制为新版本草稿');
  await query();
}

/** 工作版本为草稿：表头从未发布，或已发布后复制出了新草稿 */
function isWorkingDraft(row: FlowFormVo) {
  return row.isPublish === 0 || !!row.hasDraft;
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
      <div class="flex h-full gap-4">
        <CategoryTree
          class="hidden lg:flex"
          @changed="query()"
          @select="handleCategorySelect"
        />
        <div class="flex min-w-0 flex-1 flex-col gap-3">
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
                    v-if="hasAccessByCodes(['workflow:form:query'])"
                    size="small"
                    type="link"
                    @click="openDetail(row)"
                  >
                    详情
                  </a-button>
                  <a-button
                    size="small"
                    type="link"
                    @click="openDesign(row, !isWorkingDraft(row))"
                  >
                    {{ isWorkingDraft(row) ? '设计' : '查看' }}
                  </a-button>
                  <template v-if="isWorkingDraft(row)">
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
                  <a-button
                    v-else-if="
                      row.isPublish === 1 &&
                      hasAccessByCodes(['workflow:form:publish'])
                    "
                    size="small"
                    type="link"
                    @click="handleInvalid(row)"
                  >
                    失效
                  </a-button>
                  <a-button
                    v-if="
                      row.isPublish === 1 &&
                      !isWorkingDraft(row) &&
                      hasAccessByCodes(['workflow:form:copy'])
                    "
                    size="small"
                    type="link"
                    @click="handleCopy(row)"
                  >
                    复制新版本
                  </a-button>
                </Space>
              </template>
              <template #loading>
                <Spin :spinning="true" size="large" />
              </template>
            </VxeGrid>
          </div>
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
      <Form
        ref="formRef"
        :model="formModel"
        :rules="rules"
        :label-col="{ span: 6 }"
      >
        <FormItem label="表单编码" name="formCode" required>
          <Input
            v-model:value="formModel.formCode"
            :disabled="!!editingId"
            placeholder="字母开头，字母/数字/下划线"
          />
        </FormItem>
        <FormItem label="表单名称" name="formName" required>
          <Input
            v-model:value="formModel.formName"
            placeholder="请输入表单名称"
          />
        </FormItem>
        <FormItem label="表单类型" name="formType" required>
          <Select
            v-model:value="formModel.formType"
            :options="formTypeOptions"
          />
        </FormItem>
        <FormItem
          v-if="formModel.formType === 1"
          label="业务表单路由"
          name="formPath"
          required
        >
          <Input
            v-model:value="formModel.formPath"
            placeholder="/workflow/xxx"
          />
        </FormItem>
        <FormItem label="表单分类">
          <TreeSelect
            v-model:value="formModel.categoryId"
            :field-names="{ label: 'label', value: 'id' }"
            :tree-data="categoryOptions"
            allow-clear
            class="w-full"
            placeholder="不选表示未分类"
            show-search
            tree-default-expand-all
            tree-node-filter-prop="label"
          />
        </FormItem>
        <FormItem label="扩展">
          <Input v-model:value="formModel.ext" placeholder="可选" />
        </FormItem>
      </Form>
    </Modal>
  </Page>
</template>
