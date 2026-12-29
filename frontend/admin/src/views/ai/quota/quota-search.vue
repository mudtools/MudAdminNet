<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { AiQuotaSubjectType } from '@mud/contracts/ai';

import { computed, onMounted, ref, useTemplateRef } from 'vue';

import { aiQuotaPolicyOptions } from '@/api/ai/quota';
import { SearchForm } from '@/components/table';
import { dictLabel, getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';

import QuotaSubjectField from './quota-subject-field.vue';

const props = defineProps<{
  /** 筛选场景允许选中已停用账号，便于按历史记录查询 */
  allowInactive?: boolean;
  subjectType: AiQuotaSubjectType;
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const policyOptions = ref<{ label: string; value: string }[]>([]);
const subjectTypeOptions = computed(() =>
  getDictOptions(DictEnum.AI_QUOTA_SUBJECT_TYPE),
);

/** 主体字段随 Tab 切换标签与控件；全局默认没有主体 ID，不渲染该字段；关键词由 SearchForm 的首行关键词框承担 */
const fields = computed<SearchField[]>(() => [
  ...(props.subjectType === 'Global'
    ? []
    : [
        {
          alwaysVisible: true,
          label: dictLabel(subjectTypeOptions.value, props.subjectType),
          name: 'subjectId',
          type: 'slot' as const,
        },
      ]),
  {
    allowClear: true,
    label: 'pages.ai-quota.policyLabel',
    name: 'policyId',
    options: policyOptions.value,
    type: 'select',
  },
  {
    allowClear: true,
    label: 'pages.ai-quota.modelLabel',
    name: 'modelKey',
    placeholder: 'pages.ai-quota.modelPlaceholder',
  },
]);

const formRef = useTemplateRef<SearchFormInstance>('formRef');

function getValues() {
  return formRef.value?.getValues() ?? {};
}

function resetFields() {
  formRef.value?.resetFields();
}

/** 切换主体维度后原主体不再适用，必须清空否则会拿用户 ID 去查部门 */
function clearTarget() {
  formRef.value?.setValues({ subjectId: undefined });
}

onMounted(async () => {
  try {
    const policies = await aiQuotaPolicyOptions();
    policyOptions.value = (policies ?? []).map((policy) => ({
      label: policy.name,
      value: String(policy.id),
    }));
  } catch (error) {
    console.error(error);
  }
});

defineExpose({ clearTarget, getValues, resetFields });
</script>

<template>
  <SearchForm
    ref="formRef"
    :fields="fields"
    :keyword="{ placeholder: 'pages.ai-quota.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #field-subjectId="{ model }">
      <QuotaSubjectField
        v-model="model.subjectId"
        :allow-inactive="props.allowInactive"
        :subject-type="props.subjectType"
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
