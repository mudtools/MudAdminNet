<!-- 表单库：内置表单的草稿/发布/失效/复制/删除与设计入口 -->
<script setup lang="ts">
import type {
  FlowFormBo,
  FlowFormQueryBo,
  FlowFormVo,
} from '@/api/workflow/form/model';

import { onMounted, reactive, ref } from 'vue';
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
import { useAccess } from '@/components/access';
import {
  Button,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
  Modal,
  Popconfirm,
  Select,
  Space,
  Table,
  Tag,
} from 'antdv-next';

const router = useRouter();
const { hasAccessByCodes } = useAccess();

const loading = ref(false);
const rows = ref<FlowFormVo[]>([]);
const total = ref(0);

const query = reactive<FlowFormQueryBo & { pageNum: number; pageSize: number }>(
  {
    formName: '',
    formCode: '',
    formType: undefined,
    isPublish: undefined,
    pageNum: 1,
    pageSize: 10,
  },
);

const formTypeOptions = [
  { label: '内置表单', value: 0 },
  { label: '外挂表单', value: 1 },
];
const publishOptions = [
  { label: '未发布', value: 0 },
  { label: '已发布', value: 1 },
  { label: '已失效', value: 9 },
];

const columns = [
  { title: '表单名称', dataIndex: 'formName', key: 'formName' },
  { title: '表单编码', dataIndex: 'formCode', key: 'formCode' },
  { title: '类型', dataIndex: 'formType', key: 'formType', width: 110 },
  { title: '版本', dataIndex: 'version', key: 'version', width: 90 },
  { title: '状态', dataIndex: 'isPublish', key: 'isPublish', width: 100 },
  { title: '更新时间', dataIndex: 'updateTime', key: 'updateTime', width: 180 },
  { title: '操作', key: 'actions', width: 280, fixed: 'right' as const },
];

async function load() {
  loading.value = true;
  try {
    const page = await flowFormList({ ...query });
    rows.value = page.rows ?? [];
    total.value = Number(page.total ?? 0);
  } finally {
    loading.value = false;
  }
}

function search() {
  query.pageNum = 1;
  load();
}

function resetQuery() {
  query.formName = '';
  query.formCode = '';
  query.formType = undefined;
  query.isPublish = undefined;
  search();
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
    await load();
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
  await load();
}

async function handleInvalid(row: FlowFormVo) {
  await flowFormInvalid(row.id);
  message.success('已失效');
  await load();
}

async function handleCopy(row: FlowFormVo) {
  await flowFormCopy(row.id);
  message.success('已复制为新版本草稿');
  await load();
}

async function handleDelete(row: FlowFormVo) {
  await flowFormRemove([row.id]);
  message.success('删除成功');
  await load();
}

onMounted(load);
</script>

<template>
  <div class="p-4">
    <div class="mb-4 flex flex-wrap items-end gap-3">
      <Form layout="inline" :model="query" @finish="search">
        <FormItem label="表单名称">
          <Input
            v-model:value="query.formName"
            allow-clear
            placeholder="请输入"
          />
        </FormItem>
        <FormItem label="表单编码">
          <Input
            v-model:value="query.formCode"
            allow-clear
            placeholder="请输入"
          />
        </FormItem>
        <FormItem label="类型">
          <Select
            v-model:value="query.formType"
            :options="formTypeOptions"
            allow-clear
            class="w-36"
            placeholder="全部"
          />
        </FormItem>
        <FormItem label="状态">
          <Select
            v-model:value="query.isPublish"
            :options="publishOptions"
            allow-clear
            class="w-36"
            placeholder="全部"
          />
        </FormItem>
        <FormItem>
          <Space>
            <Button type="primary" html-type="submit">查询</Button>
            <Button @click="resetQuery">重置</Button>
          </Space>
        </FormItem>
      </Form>
      <div class="ml-auto">
        <Button
          v-if="hasAccessByCodes(['workflow:form:add'])"
          type="primary"
          @click="openCreate"
        >
          新建表单
        </Button>
      </div>
    </div>

    <Table
      row-key="id"
      :columns="columns"
      :data-source="rows"
      :loading="loading"
      :pagination="{
        current: query.pageNum,
        pageSize: query.pageSize,
        total,
        showSizeChanger: true,
        onChange: (page: number, size: number) => {
          query.pageNum = page;
          query.pageSize = size;
          load();
        },
      }"
    >
      <template #bodyCell="{ column, record }">
        <template v-if="column.key === 'formType'">
          <Tag :color="record.formType === 0 ? 'blue' : 'default'">
            {{ record.formType === 0 ? '内置表单' : '外挂表单' }}
          </Tag>
        </template>
        <template v-else-if="column.key === 'isPublish'">
          <Tag
            :color="
              record.isPublish === 1
                ? 'success'
                : record.isPublish === 9
                  ? 'error'
                  : 'default'
            "
          >
            {{
              record.isPublish === 1
                ? '已发布'
                : record.isPublish === 9
                  ? '已失效'
                  : '未发布'
            }}
          </Tag>
        </template>
        <template v-else-if="column.key === 'actions'">
          <Space>
            <Button
              type="link"
              size="small"
              @click="openDesign(record, record.isPublish !== 0)"
            >
              {{ record.isPublish === 0 ? '设计' : '查看' }}
            </Button>
            <template v-if="record.isPublish === 0">
              <Button
                v-if="hasAccessByCodes(['workflow:form:edit'])"
                type="link"
                size="small"
                @click="openEdit(record)"
              >
                编辑
              </Button>
              <Popconfirm
                title="确认发布该表单？"
                @confirm="handlePublish(record)"
              >
                <Button
                  v-if="hasAccessByCodes(['workflow:form:publish'])"
                  type="link"
                  size="small"
                >
                  发布
                </Button>
              </Popconfirm>
              <Popconfirm
                title="确认删除该草稿？"
                @confirm="handleDelete(record)"
              >
                <Button
                  v-if="hasAccessByCodes(['workflow:form:remove'])"
                  type="link"
                  danger
                  size="small"
                >
                  删除
                </Button>
              </Popconfirm>
            </template>
            <template v-else-if="record.isPublish === 1">
              <Popconfirm
                title="被流程引用的表单不能失效，确认操作？"
                @confirm="handleInvalid(record)"
              >
                <Button
                  v-if="hasAccessByCodes(['workflow:form:publish'])"
                  type="link"
                  size="small"
                >
                  失效
                </Button>
              </Popconfirm>
            </template>
            <Button
              v-if="hasAccessByCodes(['workflow:form:copy'])"
              type="link"
              size="small"
              @click="handleCopy(record)"
            >
              复制
            </Button>
          </Space>
        </template>
      </template>
    </Table>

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
  </div>
</template>
