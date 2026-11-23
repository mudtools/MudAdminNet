<!-- 表单详情：基本信息/字段清单/引用/版本历史/预览与试填（试填仅本地，不落库） -->
<script setup lang="ts">
import type {
  FlowFormCategoryTreeVo,
  FlowFormFieldVo,
  FlowFormReferencesVo,
  FlowFormUpgradePreviewVo,
  FlowFormUpgradeResultVo,
  FlowFormVersionVo,
  FlowFormVo,
} from '@/api/workflow/form/model';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  flowFormCategoryTree,
  flowFormCopy,
  flowFormFields,
  flowFormInfo,
  flowFormReferences,
  flowFormUpgradeApply,
  flowFormUpgradePreview,
  flowFormVersions,
} from '@/api/workflow/form';
import { useAccess } from '@/components/access';
import {
  Alert,
  Button,
  Card,
  Descriptions,
  Empty,
  message,
  Modal,
  Select,
  Space,
  Spin,
  Table,
  TabPane,
  Tabs,
  Tag,
} from 'antdv-next';

import FormRender from '../components/form-render.vue';
import { formTypeOptions, publishOptions } from './data';

const route = useRoute();
const router = useRouter();
const { hasAccessByCodes } = useAccess();

/** 雪花 id 超出 Number 安全整数范围，保持字符串 */
const formId = computed(() => String(route.query.id ?? ''));

const loading = ref(true);
const form = ref<FlowFormVo>();
const fields = ref<FlowFormFieldVo[]>([]);
const references = ref<FlowFormReferencesVo>();
const versions = ref<FlowFormVersionVo[]>([]);
const categoryName = ref('');
const activeTab = ref('basic');

const isDraft = computed(() => (form.value?.isPublish ?? 0) === 0);
const isInternal = computed(() => (form.value?.formType ?? 0) === 0);

function statusOption(isPublish = 0) {
  return publishOptions.find((item) => item.value === isPublish);
}

const basicItems = computed<DescriptionsProps['items']>(() => [
  { key: 'formName', label: '表单名称', content: form.value?.formName },
  { key: 'formCode', label: '表单编码', content: form.value?.formCode },
  { key: 'version', label: '版本', content: form.value?.version },
  {
    key: 'formType',
    label: '类型',
    content:
      formTypeOptions.find((item) => item.value === form.value?.formType)
        ?.label ?? '-',
  },
  {
    key: 'category',
    label: '表单分类',
    content: categoryName.value || '未分类',
  },
  {
    key: 'isPublish',
    label: '状态',
    content: statusOption(form.value?.isPublish)?.label ?? '-',
  },
  {
    key: 'references',
    label: '引用数',
    content: `${references.value?.definitions.length ?? 0} 个定义 / ${references.value?.instanceCount ?? 0} 个实例`,
  },
  { key: 'updateTime', label: '更新时间', content: form.value?.updateTime },
  { key: 'ext', label: '扩展', content: form.value?.ext || '-' },
  ...(isInternal.value
    ? []
    : [{ key: 'formPath', label: '外挂路径', content: form.value?.formPath }]),
]);

const fieldColumns: TableProps['columns'] = [
  { key: 'title', title: '字段标题', dataIndex: 'title' },
  { key: 'field', title: '字段键', dataIndex: 'field' },
  { key: 'type', title: '控件类型', dataIndex: 'type', width: 140 },
  { key: 'path', title: '字段路径', dataIndex: 'path', width: 200 },
];

const versionColumns: TableProps['columns'] = [
  { key: 'version', title: '版本', dataIndex: 'version', width: 110 },
  { key: 'formName', title: '表单名称', dataIndex: 'formName' },
  { key: 'isPublish', title: '状态', width: 100 },
  { key: 'referenceCount', title: '引用数', width: 90, align: 'center' },
  { key: 'updateTime', title: '更新时间', width: 180 },
  { key: 'action', title: '操作', width: 100 },
];

const referenceColumns: TableProps['columns'] = [
  { key: 'flowName', title: '流程名称', dataIndex: 'flowName' },
  { key: 'flowCode', title: '流程编码', dataIndex: 'flowCode' },
  { key: 'version', title: '定义版本', dataIndex: 'version', width: 100 },
  { key: 'nodeCodes', title: '绑定节点', width: 160 },
];

function findCategoryName(
  nodes: FlowFormCategoryTreeVo[],
  id: number,
): string | undefined {
  for (const node of nodes) {
    if (node.id === id) {
      return node.label;
    }
    const hit = node.children && findCategoryName(node.children, id);
    if (hit) {
      return hit;
    }
  }
  return undefined;
}

async function load() {
  if (!formId.value) {
    loading.value = false;
    return;
  }
  loading.value = true;
  try {
    const detail = await flowFormInfo(formId.value);
    form.value = detail;
    const [fieldRows, referenceRows, versionRows] = await Promise.all([
      flowFormFields(formId.value),
      flowFormReferences(formId.value),
      flowFormVersions(formId.value),
    ]);
    fields.value = fieldRows;
    references.value = referenceRows;
    versions.value = versionRows;
    categoryName.value = '';
    if (detail.categoryId) {
      const tree = await flowFormCategoryTree();
      categoryName.value =
        findCategoryName(tree, detail.categoryId) ?? '未分类';
    }
  } finally {
    loading.value = false;
  }
}

/** 版本历史点击切换详情对象（路由参数变化后重新加载） */
function openVersion(id: number) {
  if (String(id) === formId.value) {
    return;
  }
  router.replace({ path: '/workflow/formDetail/index', query: { id } });
}

function openDesign(readonly: boolean) {
  router.push({
    path: '/workflow/formDesign/index',
    query: { id: formId.value, readonly: readonly ? '1' : '0' },
  });
}

/* ---------------- 复制新版本 / 版本升级向导 ---------------- */
const upgradeColumns: TableProps['columns'] = [
  { key: 'flowName', title: '流程名称', dataIndex: 'flowName' },
  { key: 'version', title: '定义版本', dataIndex: 'version', width: 100 },
  { key: 'isPublish', title: '状态', width: 90 },
  { key: 'instanceCount', title: '实例数', width: 80, align: 'center' },
  { key: 'nodeCodes', title: '绑定', width: 120 },
  { key: 'strategy', title: '处理方式', width: 120 },
];

const upgradeResultColumns: TableProps['columns'] = [
  { key: 'flowName', title: '流程名称', dataIndex: 'flowName' },
  { key: 'version', title: '新版本', dataIndex: 'version', width: 100 },
  { key: 'mode', title: '处理方式', width: 120 },
  { key: 'instanceCount', title: '实例数', width: 80, align: 'center' },
];

const upgradeOpen = ref(false);
const upgradeLoading = ref(false);
const upgradeApplying = ref(false);
const upgradePreviewModel = ref<FlowFormUpgradePreviewVo>();
const upgradeTargetId = ref<number>();
const upgradeResults = ref<FlowFormUpgradeResultVo[]>([]);

function strategyLabel(strategy?: string) {
  return strategy === 'copy' ? '复制新版本' : '原地改绑';
}

function strategyColor(strategy?: string) {
  return strategy === 'copy' ? 'blue' : 'green';
}

async function copyVersion() {
  const newId = await flowFormCopy(formId.value);
  message.success('已复制为新版本草稿，发布后可执行升级');
  router.replace({ path: '/workflow/formDetail/index', query: { id: newId } });
}

async function openUpgrade() {
  upgradeOpen.value = true;
  upgradePreviewModel.value = undefined;
  upgradeTargetId.value = undefined;
  upgradeResults.value = [];
  upgradeLoading.value = true;
  try {
    const preview = await flowFormUpgradePreview(formId.value);
    upgradePreviewModel.value = preview;
    upgradeTargetId.value = preview.targets[0]?.id;
  } finally {
    upgradeLoading.value = false;
  }
}

async function applyUpgrade() {
  if (!upgradeTargetId.value) {
    message.warning('请选择目标版本');
    return;
  }
  upgradeApplying.value = true;
  try {
    const applied = await flowFormUpgradeApply(formId.value, {
      targetFormId: upgradeTargetId.value,
    });
    upgradeResults.value = applied.results;
    message.success('升级完成');
  } finally {
    upgradeApplying.value = false;
  }
}

function openDefinitionList() {
  router.push('/workflow/processDefinition');
}

function back() {
  router.push('/workflow/form');
}

watch(
  () => route.query.id,
  () => load(),
);
onMounted(load);
</script>

<template>
  <div class="flex h-full flex-col gap-4 p-4">
    <Card size="small">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <Space align="center">
          <Button @click="back">返回</Button>
          <span class="text-[16px] font-medium">
            {{ form?.formName ?? '表单详情' }}
          </span>
          <Tag v-if="form">{{ form.version }}</Tag>
          <Tag
            v-if="form"
            :color="statusOption(form.isPublish)?.color ?? 'default'"
          >
            {{ statusOption(form.isPublish)?.label ?? form.isPublish }}
          </Tag>
        </Space>
        <Space>
          <Button
            v-if="hasAccessByCodes(['workflow:form:copy'])"
            @click="copyVersion"
          >
            复制新版本
          </Button>
          <Button
            v-if="isInternal && hasAccessByCodes(['workflow:form:publish'])"
            @click="openUpgrade"
          >
            升级引用
          </Button>
          <Button
            v-if="isDraft && hasAccessByCodes(['workflow:form:edit'])"
            type="primary"
            @click="openDesign(false)"
          >
            编辑表单
          </Button>
          <Button v-else @click="openDesign(true)">查看设计</Button>
        </Space>
      </div>
    </Card>

    <Card class="min-h-0 flex-1 overflow-auto" size="small" :loading="loading">
      <Tabs v-model:active-key="activeTab">
        <TabPane key="basic" tab="基本信息">
          <Descriptions :column="2" bordered :items="basicItems" size="small" />
        </TabPane>

        <TabPane key="fields" tab="字段清单">
          <Alert
            v-if="fields.length === 0"
            message="该表单暂无字段（外挂表单或尚未设计内容）"
            type="info"
            show-icon
          />
          <Table
            v-else
            :columns="fieldColumns"
            :data-source="fields"
            :pagination="false"
            row-key="path"
            size="small"
          />
        </TabPane>

        <TabPane key="references" tab="引用">
          <Descriptions
            :column="3"
            bordered
            size="small"
            :items="[
              {
                key: 'published',
                label: '被发布定义引用',
                content: references?.hasPublishedReference ? '是' : '否',
              },
              {
                key: 'instance',
                label: '已有实例',
                content: references?.hasInstanceReference ? '是' : '否',
              },
              {
                key: 'count',
                label: '引用实例数',
                content: String(references?.instanceCount ?? 0),
              },
            ]"
          />
          <Table
            class="mt-3"
            :columns="referenceColumns"
            :data-source="references?.definitions ?? []"
            :pagination="false"
            row-key="definitionId"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <span v-if="column.key === 'flowName'">
                {{ record.flowName ?? '-' }}
              </span>
              <span v-else-if="column.key === 'nodeCodes'">
                {{
                  record.nodeCodes?.length
                    ? record.nodeCodes.join('/')
                    : '定义级'
                }}
              </span>
            </template>
          </Table>
        </TabPane>

        <TabPane key="versions" tab="版本历史">
          <Table
            :columns="versionColumns"
            :data-source="versions"
            :pagination="false"
            row-key="id"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <Tag
                v-if="column.key === 'isPublish'"
                :color="statusOption(record.isPublish)?.color ?? 'default'"
              >
                {{ statusOption(record.isPublish)?.label ?? record.isPublish }}
              </Tag>
              <template v-else-if="column.key === 'action'">
                <a
                  v-if="String(record.id) !== formId"
                  @click="openVersion(record.id)"
                >
                  查看此版本
                </a>
                <span v-else class="text-gray-400">当前版本</span>
              </template>
            </template>
          </Table>
        </TabPane>

        <TabPane key="preview" tab="预览与试填">
          <template v-if="isInternal">
            <Alert
              class="mb-3"
              message="试填仅在本地演示渲染效果，不会保存任何数据"
              type="info"
              show-icon
            />
            <FormRender v-if="form?.formContent" :content="form.formContent" />
            <Empty v-else description="该表单尚未设计内容" />
          </template>
          <Alert
            v-else
            :message="`外挂表单由业务页面承载（路由：${form?.formPath || '-'}），不支持在线预览`"
            type="warning"
            show-icon
          />
        </TabPane>
      </Tabs>
    </Card>

    <Modal
      v-model:open="upgradeOpen"
      :footer="null"
      title="版本升级向导"
      width="760"
    >
      <Spin :spinning="upgradeLoading">
        <template v-if="upgradePreviewModel">
          <Alert
            v-if="upgradePreviewModel.targets.length === 0"
            message="同编码暂无已发布的其它版本：请先「复制新版本」并在表单库发布后再执行升级。"
            show-icon
            type="warning"
          />
          <template v-else>
            <Alert
              class="mb-3"
              message="已有实例的定义会复制新版本并改绑（旧实例继续用旧表单）；无实例的定义直接原地改绑。新版本为草稿，需逐条发布。"
              show-icon
              type="info"
            />
            <div class="mb-3 flex items-center gap-2">
              <span class="shrink-0">升级到</span>
              <Select
                v-model:value="upgradeTargetId"
                :options="
                  upgradePreviewModel.targets.map((item) => ({
                    value: item.id,
                    label: `${item.version ?? '-'} · ${item.formName ?? '-'}`,
                  }))
                "
                class="flex-1"
              />
            </div>
            <Table
              :columns="upgradeColumns"
              :data-source="upgradePreviewModel.definitions"
              :pagination="false"
              row-key="definitionId"
              size="small"
            >
              <template #bodyCell="{ column, record }">
                <Tag
                  v-if="column.key === 'isPublish'"
                  :color="statusOption(record.isPublish)?.color ?? 'default'"
                >
                  {{
                    statusOption(record.isPublish)?.label ?? record.isPublish
                  }}
                </Tag>
                <span v-else-if="column.key === 'nodeCodes'">
                  {{
                    record.nodeCodes?.length
                      ? record.nodeCodes.join('/')
                      : '定义级'
                  }}
                </span>
                <Tag
                  v-else-if="column.key === 'strategy'"
                  :color="strategyColor(record.strategy)"
                >
                  {{ strategyLabel(record.strategy) }}
                </Tag>
              </template>
            </Table>
            <div class="mt-3 flex justify-end gap-2">
              <Button @click="upgradeOpen = false">取消</Button>
              <Button
                :loading="upgradeApplying"
                type="primary"
                @click="applyUpgrade"
              >
                执行升级
              </Button>
            </div>
          </template>

          <div v-if="upgradeResults.length > 0" class="mt-4">
            <Alert
              message="升级完成：复制出的定义版本为草稿，请到「流程定义」逐条发布。"
              show-icon
              type="success"
            />
            <Table
              class="mt-2"
              :columns="upgradeResultColumns"
              :data-source="upgradeResults"
              :pagination="false"
              row-key="definitionId"
              size="small"
            >
              <template #bodyCell="{ column, record }">
                <Tag
                  v-if="column.key === 'mode'"
                  :color="strategyColor(record.mode)"
                >
                  {{ strategyLabel(record.mode) }}
                </Tag>
              </template>
            </Table>
            <div class="mt-2 text-right">
              <Button type="link" @click="openDefinitionList">
                前往流程定义
              </Button>
            </div>
          </div>
        </template>
      </Spin>
    </Modal>
  </div>
</template>
