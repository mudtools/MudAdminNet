<!-- 表单详情：基本信息/字段清单/引用/版本历史/预览与试填（试填仅本地，不落库） -->
<script setup lang="ts">
import type {
  FlowFormCategoryTreeVo,
  FlowFormFieldVo,
  FlowFormReferencesVo,
  FlowFormVersionVo,
  FlowFormVo,
} from '@/api/workflow/form/model';
import type { DescriptionsProps, TableProps } from 'antdv-next';

import { computed, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import {
  flowFormCategoryTree,
  flowFormCopy,
  flowFormFields,
  flowFormInfo,
  flowFormReferences,
  flowFormVersions,
} from '@/api/workflow/form';
import { useAccess } from '@/components/access';
import { renderDict } from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { FormRender } from '@mud/workflow/views/start';
import {
  Alert,
  Button,
  Card,
  Descriptions,
  Empty,
  message,
  Space,
  Table,
  TabPane,
  Tabs,
  Tag,
} from 'antdv-next';

const route = useRoute();
const router = useRouter();
const { hasAccessByCodes } = useAccess();
const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/** 雪花 id 超出 Number 安全整数范围，保持字符串 */
const formId = computed(() => String(route.query.id ?? ''));

const loading = ref(true);
const loadError = ref('');
const form = ref<FlowFormVo>();
const fields = ref<FlowFormFieldVo[]>([]);
const references = ref<FlowFormReferencesVo>();
const versions = ref<FlowFormVersionVo[]>([]);
const categoryName = ref('');
const activeTab = ref('basic');
let loadSeq = 0;

const isDraft = computed(
  () => (form.value?.isPublish ?? 0) === 0 || !!form.value?.hasDraft,
);
const isInternal = computed(() => (form.value?.formType ?? 0) === 0);

const basicItems = computed<DescriptionsProps['items']>(() => [
  {
    key: 'formName',
    label: t('pages.workflow.form.name'),
    content: form.value?.formName,
  },
  {
    key: 'formCode',
    label: t('pages.workflow.form.code'),
    content: form.value?.formCode,
  },
  {
    key: 'version',
    label: t('pages.workflow.form.version'),
    content: form.value?.version,
  },
  {
    key: 'formType',
    label: t('pages.workflow.form.type'),
    content: renderDict(form.value?.formType ?? '', DictEnum.WF_FORM_TYPE),
  },
  {
    key: 'category',
    label: t('pages.workflow.form.category'),
    content: categoryName.value || t('pages.workflow.form.uncategorized'),
  },
  {
    key: 'isPublish',
    label: t('pages.common.status'),
    content: renderDict(
      form.value?.isPublish ?? '',
      DictEnum.WF_FORM_PUBLISH_STATUS,
    ),
  },
  {
    key: 'references',
    label: t('pages.workflow.form.referenceCount'),
    content: t('pages.workflow.form.referenceSummary', {
      definitions: references.value?.definitions.length ?? 0,
      instances: references.value?.instanceCount ?? 0,
    }),
  },
  {
    key: 'updateTime',
    label: t('pages.workflow.form.updateTime'),
    content: formatDateTime(form.value?.updateTime ?? undefined) || '-',
  },
  {
    key: 'ext',
    label: t('pages.workflow.form.ext'),
    content: form.value?.ext || '-',
  },
  ...(isInternal.value
    ? []
    : [
        {
          key: 'formPath',
          label: t('pages.workflow.form.formPath'),
          content: form.value?.formPath,
        },
      ]),
]);

const fieldColumns: TableProps['columns'] = [
  {
    key: 'title',
    title: t('pages.workflow.form.fieldTitle'),
    dataIndex: 'title',
  },
  {
    key: 'field',
    title: t('pages.workflow.form.fieldKey'),
    dataIndex: 'field',
  },
  {
    key: 'type',
    title: t('pages.workflow.form.fieldControlType'),
    dataIndex: 'type',
    width: 140,
  },
  {
    key: 'path',
    title: t('pages.workflow.form.fieldPath'),
    dataIndex: 'path',
    width: 200,
  },
];

const versionColumns: TableProps['columns'] = [
  {
    key: 'version',
    title: t('pages.workflow.form.version'),
    dataIndex: 'version',
    width: 110,
  },
  {
    key: 'formName',
    title: t('pages.workflow.form.name'),
    dataIndex: 'formName',
  },
  {
    key: 'isPublish',
    title: t('pages.common.status'),
    width: 100,
  },
  {
    key: 'referenceCount',
    title: t('pages.workflow.form.referenceCount'),
    width: 90,
    align: 'center',
  },
  {
    key: 'publishedAt',
    title: t('pages.workflow.form.publishedAt'),
    width: 180,
  },
  {
    key: 'updateTime',
    title: t('pages.workflow.form.updateTime'),
    width: 180,
  },
];

const referenceColumns: TableProps['columns'] = [
  {
    key: 'flowName',
    title: t('pages.workflow.form.flowName'),
    dataIndex: 'flowName',
  },
  {
    key: 'flowCode',
    title: t('pages.workflow.form.flowCode'),
    dataIndex: 'flowCode',
  },
  {
    key: 'version',
    title: t('pages.workflow.form.definitionVersion'),
    dataIndex: 'version',
    width: 100,
  },
  {
    key: 'nodeCodes',
    title: t('pages.workflow.form.boundNodes'),
    width: 160,
  },
];

function findCategoryName(
  nodes: FlowFormCategoryTreeVo[],
  id: string,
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
  const current = ++loadSeq;
  loadError.value = '';
  const id = formId.value;
  if (!id) {
    loading.value = false;
    form.value = undefined;
    fields.value = [];
    references.value = undefined;
    versions.value = [];
    categoryName.value = '';
    return;
  }
  loading.value = true;
  form.value = undefined;
  fields.value = [];
  references.value = undefined;
  versions.value = [];
  categoryName.value = '';
  try {
    const detail = await flowFormInfo(id);
    if (current !== loadSeq) return;
    const [fieldRows, referenceRows, versionRows] = await Promise.all([
      flowFormFields(id),
      flowFormReferences(id),
      flowFormVersions(id),
    ]);
    if (current !== loadSeq) return;
    form.value = detail;
    fields.value = fieldRows;
    references.value = referenceRows;
    versions.value = versionRows;
    if (detail.categoryId) {
      const tree = await flowFormCategoryTree();
      if (current !== loadSeq) return;
      categoryName.value =
        findCategoryName(tree, detail.categoryId) ??
        t('pages.workflow.form.uncategorized');
    }
  } catch (error) {
    if (current !== loadSeq) return;
    loadError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.form.detailLoadFailed');
  } finally {
    if (current === loadSeq) loading.value = false;
  }
}

function openDesign(readonly: boolean) {
  router.push({
    path: '/workflow/formDesign/index',
    query: { id: formId.value, readonly: readonly ? '1' : '0' },
  });
}

async function copyVersion() {
  try {
    await flowFormCopy(formId.value);
    message.success(t('pages.workflow.form.copySuccessHint'));
    await load();
  } catch (error) {
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.form.copyFailed'),
    );
  }
}

function back() {
  router.push('/workflow/formCenter/library');
}

watch(
  () => route.query.id,
  () => load(),
);
onMounted(load);
onBeforeUnmount(() => {
  loadSeq++;
});
</script>

<template>
  <div class="flex h-full flex-col gap-4 p-4">
    <Alert v-if="loadError" type="error" show-icon :message="loadError" />
    <Card size="small">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <Space align="center">
          <Button @click="back">{{ $t('pages.workflow.form.back') }}</Button>
          <span class="text-[16px] font-medium">
            {{ form?.formName ?? $t('pages.workflow.form.detailTitle') }}
          </span>
          <Tag v-if="form">{{ form.version }}</Tag>
          <component
            :is="
              renderDict(
                form?.isPublish ?? '',
                DictEnum.WF_FORM_PUBLISH_STATUS,
                {
                  fallback: String(form?.isPublish ?? ''),
                },
              )
            "
          />
        </Space>
        <Space>
          <Button
            v-if="hasAccessByCodes(['workflow:form:copy'])"
            @click="copyVersion"
          >
            {{ $t('pages.workflow.form.copyNewVersion') }}
          </Button>
          <Button
            v-if="isDraft && hasAccessByCodes(['workflow:form:edit'])"
            type="primary"
            @click="openDesign(false)"
          >
            {{ $t('pages.workflow.form.editTitle') }}
          </Button>
          <Button v-else @click="openDesign(true)">
            {{ $t('pages.workflow.form.view') }}
          </Button>
        </Space>
      </div>
    </Card>

    <Card class="min-h-0 flex-1 overflow-auto" size="small" :loading="loading">
      <Tabs v-model:active-key="activeTab">
        <TabPane key="basic" :tab="$t('pages.workflow.form.basicInfo')">
          <Descriptions :column="2" bordered :items="basicItems" size="small" />
        </TabPane>

        <TabPane key="fields" :tab="$t('pages.workflow.form.fieldList')">
          <Alert
            v-if="fields.length === 0"
            :message="$t('pages.workflow.form.noFields')"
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

        <TabPane key="references" :tab="$t('pages.workflow.form.references')">
          <Descriptions
            :column="3"
            bordered
            size="small"
            :items="[
              {
                key: 'published',
                label: $t('pages.workflow.form.publishedReference'),
                content: references?.hasPublishedReference
                  ? $t('pages.workflow.form.yes')
                  : $t('pages.workflow.form.no'),
              },
              {
                key: 'instance',
                label: $t('pages.workflow.form.instanceReference'),
                content: references?.hasInstanceReference
                  ? $t('pages.workflow.form.yes')
                  : $t('pages.workflow.form.no'),
              },
              {
                key: 'count',
                label: $t('pages.workflow.form.referenceCount'),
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
                    : $t('pages.workflow.form.definitionLevel')
                }}
              </span>
            </template>
          </Table>
        </TabPane>

        <TabPane key="versions" :tab="$t('pages.workflow.form.versionHistory')">
          <Table
            :columns="versionColumns"
            :data-source="versions"
            :pagination="false"
            row-key="id"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'isPublish'">
                <component
                  :is="
                    renderDict(
                      record.isPublish ?? '',
                      DictEnum.WF_FORM_PUBLISH_STATUS,
                      {
                        fallback: String(record.isPublish ?? ''),
                      },
                    )
                  "
                />
              </template>
              <span v-else-if="column.key === 'publishedAt'">
                {{ formatDateTime(record.publishedAt) || '-' }}
              </span>
              <span v-else-if="column.key === 'updateTime'">
                {{ formatDateTime(record.updateTime) || '-' }}
              </span>
            </template>
          </Table>
        </TabPane>

        <TabPane key="preview" :tab="$t('pages.workflow.form.previewFill')">
          <template v-if="isInternal">
            <Alert
              class="mb-3"
              :message="$t('pages.workflow.form.previewHint')"
              type="info"
              show-icon
            />
            <FormRender v-if="form?.formContent" :content="form.formContent" />
            <Empty
              v-else
              :description="$t('pages.workflow.form.noDesignContent')"
            />
          </template>
          <Alert
            v-else
            :message="
              $t('pages.workflow.form.externalPreviewHint', {
                path: form?.formPath || '-',
              })
            "
            type="warning"
            show-icon
          />
        </TabPane>
      </Tabs>
    </Card>
  </div>
</template>
