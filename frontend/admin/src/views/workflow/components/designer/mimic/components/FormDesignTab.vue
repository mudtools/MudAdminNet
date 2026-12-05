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
import { useI18n } from '@mud/ui/locales';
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

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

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
  if (status === 1) return t('pages.workflow.mimic.status.published');
  if (status === 9) return t('pages.workflow.mimic.status.invalid');
  if (status === 0) return t('pages.workflow.mimic.status.workingDraft');
  return t('pages.workflow.mimic.status.unsaved');
});
const statusColor = computed(() =>
  formDesign.value?.status === 1 ? 'green' : 'default',
);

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
      ? t('pages.workflow.mimic.formDesign.descriptorInvalidJsonDetail', {
          detail,
        })
      : t('pages.workflow.mimic.formDesign.descriptorInvalidJson');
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
        throw new Error(t('pages.workflow.mimic.formDesign.needVersion'));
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
        error instanceof Error
          ? error.message
          : t('pages.workflow.mimic.formDesign.loadFailed');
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
    return [t('pages.workflow.mimic.formDesign.newFormCodeRequired')];
  if (isNewOnline.value && !formName.value)
    return [t('pages.workflow.mimic.formDesign.newFormNameRequired')];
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
        <h3 class="text-sm font-semibold">
          {{ $t('pages.workflow.mimic.formDesign.title') }}
        </h3>
        <p class="text-muted-foreground mt-1 text-xs">
          {{ $t('pages.workflow.mimic.formDesign.desc') }}
        </p>
      </div>
      <Tag v-if="isOnline" :color="statusColor">
        {{ statusText }}
      </Tag>
    </div>

    <Alert
      v-if="!isOnline && !isBusiness"
      type="info"
      show-icon
      :message="$t('pages.workflow.mimic.formDesign.noForm')"
    />
    <Alert
      v-else-if="isBusiness"
      type="info"
      show-icon
      :message="$t('pages.workflow.mimic.formDesign.businessDesc')"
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
          {{ $t('pages.workflow.mimic.formDesign.formCode') }}
          <Input
            v-model:value="formCode"
            :disabled="disabled"
            :placeholder="
              $t('pages.workflow.mimic.formDesign.formCodePlaceholder')
            "
          />
        </label>
        <label class="flex flex-col gap-1 text-xs">
          {{ $t('pages.workflow.mimic.formDesign.formName') }}
          <Input
            v-model:value="formName"
            :disabled="disabled"
            :placeholder="
              $t('pages.workflow.mimic.formDesign.formNamePlaceholder')
            "
          />
        </label>
        <label class="flex flex-col gap-1 text-xs">
          {{ $t('pages.workflow.mimic.formDesign.category') }}
          <TreeSelect
            v-model:value="categoryId"
            :tree-data="categories"
            :field-names="categoryFieldNames"
            :disabled="disabled"
            allow-clear
            show-search
            tree-default-expand-all
            :placeholder="$t('pages.workflow.mimic.formDesign.uncategorized')"
          />
        </label>
      </div>
      <div v-else class="text-muted-foreground flex flex-wrap gap-2 text-xs">
        <span>{{
          $t('pages.workflow.mimic.formDesign.form', {
            value: formDesign?.formName || onlineBinding?.formId,
          })
        }}</span>
        <span>{{
          $t('pages.workflow.mimic.formDesign.code', {
            value: formDesign?.formCode || '-',
          })
        }}</span>
        <span>{{
          $t('pages.workflow.mimic.formDesign.versionId', {
            value: onlineBinding?.formVersionId || '-',
          })
        }}</span>
        <span>{{
          $t('pages.workflow.mimic.formDesign.designVersion', {
            value: formDesign?.version ?? '-',
          })
        }}</span>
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
          {{
            $t('pages.workflow.mimic.formDesign.businessRoute', {
              value: binding?.kind === 'BUSINESS' ? binding.route : '',
            })
          }}
        </span>
        <Button
          size="small"
          :disabled="disabled"
          @click="applyBusinessDescriptor"
        >
          {{ $t('pages.workflow.mimic.formDesign.applyDescriptor') }}
        </Button>
      </div>
      <TextArea
        v-model:value="descriptorText"
        :disabled="disabled"
        :auto-size="{ minRows: 14, maxRows: 26 }"
        placeholder='{"schemaVersion":1,"engine":"business-descriptor","route":"system/process/approve","fields":[]}'
      />
      <p class="text-muted-foreground text-xs">
        {{ $t('pages.workflow.mimic.formDesign.descriptorHint') }}
      </p>
    </template>

    <div class="flex justify-end">
      <Button size="small" @click="openLibrary">{{
        $t('pages.workflow.mimic.formDesign.goLibrary')
      }}</Button>
    </div>
  </div>
</template>
