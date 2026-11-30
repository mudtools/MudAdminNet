<script setup lang="ts">
import type { FlowFormCategoryTreeVo } from '@/api/workflow/form/model';
import type {
  WorkflowBusinessFormDescriptor,
  WorkflowFormDesign,
} from '@mud/contracts/workflow';
import type { FormRuleSchema } from '@mud/workflow/views/start';

import { computed, onMounted, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { flowFormCategoryTree, flowFormVersion } from '@/api/workflow/form';
import WorkflowFormDesigner from '@/views/workflow/form/components/WorkflowFormDesigner.vue';
import { validateBusinessFormDescriptor } from '@mud/workflow/core';
import {
  emptyFormRule,
  parseFormRule,
  stringifyFormRule,
  validateFormRule,
} from '@mud/workflow/views/start';
import {
  Alert,
  Button,
  Input,
  Spin,
  Tag,
  TextArea,
  TreeSelect,
} from 'antdv-next';

import { useFlowEditor } from '../composables/use-flow-editor';

defineOptions({ name: 'FormDesignTab' });

defineProps<{ disabled?: boolean }>();
const emit = defineEmits<{
  baseline: [schema: string];
}>();

const editor = useFlowEditor();
const router = useRouter();
const document = editor.document;
const designer = ref<{
  getSchema: () => FormRuleSchema;
  validate: () => string[];
}>();
const schema = ref<FormRuleSchema>(emptyFormRule());
const loading = ref(false);
const loadError = ref('');
const categories = ref<FlowFormCategoryTreeVo[]>([]);
const descriptorText = ref('');
const descriptorError = ref('');
let loadSequence = 0;

const binding = computed(() => document.value.formBinding);
const isOnline = computed(() => binding.value?.kind === 'ONLINE');
const isBusiness = computed(() => binding.value?.kind === 'BUSINESS');
const isNewOnline = computed(
  () => binding.value?.kind === 'ONLINE' && !binding.value.formId,
);
const onlineBinding = computed(() =>
  binding.value?.kind === 'ONLINE' ? binding.value : null,
);
const formDesign = computed(() =>
  isOnline.value ? document.value.formDesign : undefined,
);
const bindingKey = computed(() => JSON.stringify(binding.value));
const categoryFieldNames = {
  children: 'children',
  label: 'label',
  value: 'id',
};

const formCode = computed({
  get: () => formDesign.value?.formCode ?? '',
  set: (value: string) => updateNewFormMeta({ formCode: value.trim() }),
});
const formName = computed({
  get: () => formDesign.value?.formName ?? '',
  set: (value: string) => updateNewFormMeta({ formName: value.trim() }),
});
const categoryId = computed({
  get: () => formDesign.value?.categoryId ?? '',
  set: (value: string) => updateNewFormMeta({ categoryId: value }),
});
const statusText = computed(() => {
  const status = formDesign.value?.status;
  if (status === 1) return '已发布';
  if (status === 9) return '已失效';
  if (status === 0) return '工作草稿';
  return '未保存';
});

function parseSchema(value: WorkflowFormDesign['schema']): FormRuleSchema {
  if (value && typeof value === 'object') {
    return parseFormRule(JSON.stringify(value));
  }
  return parseFormRule(value);
}

function currentDescriptor(): undefined | WorkflowBusinessFormDescriptor {
  const value = document.value.startExt?.BusinessFormDescriptor;
  if (!value) return undefined;
  if (typeof value === 'string') {
    try {
      return JSON.parse(value) as WorkflowBusinessFormDescriptor;
    } catch {
      return undefined;
    }
  }
  return value as WorkflowBusinessFormDescriptor;
}

function updateNewFormMeta(patch: Partial<WorkflowFormDesign>) {
  if (!isNewOnline.value) return;
  editor.commit(
    (draft) => {
      draft.formDesign = {
        formId: '',
        formVersionId: '',
        version: 0,
        status: 0,
        schema: stringifyFormRule(schema.value),
        ...draft.formDesign,
        ...patch,
      };
    },
    { historyKey: 'flow.form.meta' },
  );
}

function updateSchema(value: FormRuleSchema) {
  schema.value = value;
  if (!isOnline.value) return;
  const text = stringifyFormRule(value);
  editor.commit(
    (draft) => {
      const current = draft.formDesign;
      draft.formDesign = {
        formId: onlineBinding.value?.formId ?? '',
        formVersionId: onlineBinding.value?.formVersionId ?? '',
        version: current?.version ?? 0,
        status: current?.status ?? 0,
        formCode: current?.formCode,
        formName: current?.formName,
        categoryId: current?.categoryId,
        formContentHash: current?.formContentHash,
        schema: text,
      };
    },
    { historyKey: 'flow.form.schema' },
  );
}

function applyBusinessDescriptor(): string[] {
  if (!isBusiness.value || binding.value?.kind !== 'BUSINESS') return [];
  descriptorError.value = '';
  try {
    const parsed = JSON.parse(descriptorText.value) as unknown;
    const error = validateBusinessFormDescriptor(parsed, binding.value.route);
    if (error) {
      descriptorError.value = error;
      return [error];
    }
    editor.commit((draft) => {
      draft.startExt = {
        ...draft.startExt,
        BusinessFormDescriptor: parsed,
      };
    });
    descriptorText.value = JSON.stringify(parsed, null, 2);
    return [];
  } catch (error) {
    const detail = error instanceof Error ? error.message : '';
    descriptorError.value = detail
      ? `业务表单描述符不是合法 JSON：${detail}`
      : '业务表单描述符不是合法 JSON';
    return [descriptorError.value];
  }
}

watch(
  bindingKey,
  async () => {
    const request = ++loadSequence;
    loadError.value = '';
    if (!isOnline.value) {
      if (isBusiness.value) {
        descriptorText.value = JSON.stringify(
          currentDescriptor() ?? {},
          null,
          2,
        );
      }
      return;
    }
    if (binding.value?.kind !== 'ONLINE') return;
    const current = document.value.formDesign;
    if (
      current?.formId === binding.value.formId &&
      current.formVersionId === binding.value.formVersionId &&
      current.schema
    ) {
      schema.value = parseSchema(current.schema);
      emit('baseline', stringifyFormRule(schema.value));
      return;
    }

    loading.value = true;
    try {
      if (!binding.value.formId) {
        const next = emptyFormRule();
        schema.value = next;
        editor.commit((draft) => {
          draft.formDesign = {
            formId: '',
            formVersionId: '',
            version: 0,
            status: 0,
            schema: stringifyFormRule(next),
          };
        });
        emit('baseline', stringifyFormRule(next));
        return;
      }
      if (!binding.value.formVersionId) {
        throw new Error('请先在基础设置中选择在线表单的精确版本或工作草稿');
      }
      const detail = await flowFormVersion(
        binding.value.formId,
        binding.value.formVersionId,
      );
      if (request !== loadSequence) return;
      const next = parseSchema(detail.schema);
      schema.value = next;
      editor.commit((draft) => {
        draft.formDesign = {
          formId: detail.formId,
          formVersionId: detail.formVersionId,
          version: detail.version ?? 0,
          status: detail.status,
          formCode: detail.formCode ?? undefined,
          formName: detail.formName ?? undefined,
          categoryId: detail.categoryId ?? undefined,
          formContentHash: detail.formContentHash ?? undefined,
          schema: stringifyFormRule(next),
        };
      });
      emit('baseline', stringifyFormRule(next));
    } catch (error) {
      if (request !== loadSequence) return;
      loadError.value =
        error instanceof Error ? error.message : '在线表单设计载荷加载失败';
    } finally {
      if (request === loadSequence) loading.value = false;
    }
  },
  { immediate: true },
);

watch(
  () => document.value.formDesign?.schema,
  (value) => {
    if (!isOnline.value || !value || loading.value) return;
    try {
      schema.value = parseSchema(value);
    } catch {
      // 父级字段目录会展示 Schema 错误并阻断保存。
    }
  },
);

function validate(): string[] {
  if (isBusiness.value) return applyBusinessDescriptor();
  if (!isOnline.value) return [];
  const errors = designer.value?.validate() ?? validateFormRule(schema.value);
  if (errors.length > 0) return errors;
  if (isNewOnline.value && !formCode.value)
    return ['新增在线表单必须填写表单编码'];
  if (isNewOnline.value && !formName.value)
    return ['新增在线表单必须填写表单名称'];
  return loadError.value ? [loadError.value] : [];
}

function openLibrary() {
  router.push('/workflow/formCenter/library');
}

defineExpose({ validate });

onMounted(async () => {
  try {
    categories.value = await flowFormCategoryTree();
  } catch {
    categories.value = [];
  }
});
</script>

<template>
  <div class="mx-auto flex w-full max-w-[1180px] flex-col gap-4 px-4 py-5">
    <div class="flex flex-wrap items-center justify-between gap-3">
      <div>
        <h3 class="text-sm font-semibold">表单设计</h3>
        <p class="text-muted-foreground mt-1 text-xs">
          流程定义与表单草稿原子保存；发布时固化当前精确版本。
        </p>
      </div>
      <Tag
        v-if="isOnline"
        :color="statusText === '已发布' ? 'green' : 'default'"
      >
        {{ statusText }}
      </Tag>
    </div>

    <Alert
      v-if="!isOnline && !isBusiness"
      type="info"
      show-icon
      message="当前为无表单流程。如需表单，请先在「基础设置」切换表单类型。"
    />
    <Alert
      v-else-if="isBusiness"
      type="info"
      show-icon
      message="业务表单由宿主路由渲染；描述符仅声明可参与条件与权限的字段，不携带业务数据。"
    />
    <Alert v-if="loadError" type="error" show-icon :message="loadError" />
    <Alert
      v-if="descriptorError"
      type="error"
      show-icon
      :message="descriptorError"
    />

    <template v-if="isOnline">
      <div v-if="isNewOnline" class="grid gap-3 md:grid-cols-3">
        <label class="flex flex-col gap-1 text-xs">
          表单编码
          <Input
            v-model:value="formCode"
            :disabled="disabled"
            placeholder="请输入唯一表单编码"
          />
        </label>
        <label class="flex flex-col gap-1 text-xs">
          表单名称
          <Input
            v-model:value="formName"
            :disabled="disabled"
            placeholder="请输入表单名称"
          />
        </label>
        <label class="flex flex-col gap-1 text-xs">
          表单分类
          <TreeSelect
            v-model:value="categoryId"
            :tree-data="categories"
            :field-names="categoryFieldNames"
            :disabled="disabled"
            allow-clear
            show-search
            tree-default-expand-all
            placeholder="未分类"
          />
        </label>
      </div>
      <div v-else class="text-muted-foreground flex flex-wrap gap-2 text-xs">
        <span>表单：{{ formDesign?.formName || onlineBinding?.formId }}</span>
        <span>编码：{{ formDesign?.formCode || '-' }}</span>
        <span>精确版本 ID：{{ onlineBinding?.formVersionId || '-' }}</span>
        <span>设计版本：{{ formDesign?.version ?? '-' }}</span>
      </div>

      <Spin :spinning="loading">
        <div class="h-[calc(100vh-360px)] min-h-[420px]">
          <WorkflowFormDesigner
            ref="designer"
            :model-value="schema"
            :readonly="disabled"
            :disabled="disabled || loading"
            @update:model-value="updateSchema"
          />
        </div>
      </Spin>
    </template>

    <template v-else-if="isBusiness">
      <div class="flex items-center justify-between gap-3">
        <span class="text-muted-foreground text-xs">
          业务路由：{{ binding?.kind === 'BUSINESS' ? binding.route : '' }}
        </span>
        <Button
          size="small"
          :disabled="disabled"
          @click="applyBusinessDescriptor"
        >
          应用描述符
        </Button>
      </div>
      <TextArea
        v-model:value="descriptorText"
        :disabled="disabled"
        :auto-size="{ minRows: 14, maxRows: 26 }"
        placeholder='{"schemaVersion":1,"engine":"business-descriptor","route":"system/process/approve","fields":[]}'
      />
      <p class="text-muted-foreground text-xs">
        保存前会校验 JSON、route
        一致性与字段描述符；缺失或非法描述符将阻断保存。
      </p>
    </template>

    <div class="flex justify-end">
      <Button size="small" @click="openLibrary">前往表单库</Button>
    </div>
  </div>
</template>
