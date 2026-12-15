<script setup lang="ts">
import type { SearchField, SearchFormInstance } from '@/components/table';
import type { AiQuotaTargetType } from '@mud/contracts/ai';

import { computed, useTemplateRef } from 'vue';

import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect } from '@/components';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { SearchForm } from '@/components/table';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';

const props = defineProps<{
  targetType: AiQuotaTargetType;
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

// 选择器与部门树组件的取值均为字符串主键，提交时再交给查询/保存参数
/** 额度查询需要能命中已停用账号，仅展示状态不置灰 */
const userSource = createUserSelectorSource({ disableInactive: false });

/** 目标字段随用户/部门维度切换标签与控件；关键词由 SearchForm 的首行关键词框承担 */
const fields = computed<SearchField[]>(() => [
  {
    alwaysVisible: true,
    label:
      props.targetType === 'User'
        ? 'pages.ai-quota.userTargetLabel'
        : 'pages.ai-quota.deptTargetLabel',
    name: 'targetId',
    type: 'slot',
  },
]);

const formRef = useTemplateRef<SearchFormInstance>('formRef');

function getValues() {
  return formRef.value?.getValues() ?? {};
}

function resetFields() {
  formRef.value?.resetFields();
}

/** 切换用户/部门维度后原目标不再适用，必须清空否则会拿用户 ID 去查部门 */
function clearTarget() {
  formRef.value?.setValues({ targetId: undefined });
}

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
    <template #field-targetId="{ model }">
      <SelectorField
        v-if="props.targetType === 'User'"
        v-model="model.targetId"
        :columns="userSelectorColumns(t)"
        :labels="userSelectorLabels(t)"
        :placeholder="t('pages.ai-quota.userTargetPlaceholder')"
        :source="userSource"
        :status-options="userStatusOptions(t)"
        :title="t('pages.ai-quota.userTargetLabel')"
      />
      <DeptTreeSelect
        v-else
        v-model:value="model.targetId"
        :api="getDeptTree"
        :placeholder="t('pages.ai-quota.deptTargetPlaceholder')"
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
