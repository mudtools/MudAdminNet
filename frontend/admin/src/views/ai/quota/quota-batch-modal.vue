<script setup lang="ts">
import type { AntdFormRules } from '@/types/form';
import type { AiQuotaSubjectType } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiModelList } from '@/api/ai/model';
import { aiQuotaBatch, aiQuotaPolicyOptions } from '@/api/ai/quota';
import { useVbenModal } from '@/components';
import { FormSelect as Select } from '@/components/global/form';
import { getPopupContainer } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { formLabelCol } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem, RadioGroup } from 'antdv-next';

import QuotaSubjectField from './quota-subject-field.vue';

/**
 * 批量绑定：同一主体类型下多选主体，一次下发同一个策略与模型；
 * 冲突策略默认「跳过」，覆盖会把已存在的绑定改成所选策略。
 */
const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface FormData {
  modelKey?: string;
  onConflict: 'overwrite' | 'skip';
  policyId?: string;
  subjectIds: string[];
  subjectType: AiQuotaSubjectType;
}

const formInstance = ref<FormInstance>();
const formData = ref<FormData>({
  onConflict: 'skip',
  subjectIds: [],
  subjectType: 'User',
});
const policyOptions = ref<{ label: string; value: string }[]>([]);
const modelOptions = ref<{ label: string; value: string }[]>([]);

const subjectTypeOptions = computed(() => [
  { label: t('pages.ai-quota.tabUser'), value: 'User' },
  { label: t('pages.ai-quota.tabDept'), value: 'Dept' },
  { label: t('pages.ai-quota.tabRole'), value: 'Role' },
]);

const conflictOptions = computed(() => [
  { label: t('pages.ai-quota.batchSkip'), value: 'skip' },
  { label: t('pages.ai-quota.batchOverwrite'), value: 'overwrite' },
]);

const formRules = computed<AntdFormRules<FormData>>(() => ({
  policyId: [{ message: t('pages.ai-quota.policyRequired'), required: true }],
  subjectIds: [
    { message: t('pages.ai-quota.subjectRequired'), required: true },
  ],
}));

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

const [BasicModal, modalApi] = useVbenModal({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      await Promise.all([loadPolicyOptions(), loadModelOptions()]);
      formData.value = {
        modelKey: '',
        onConflict: 'skip',
        policyId: undefined,
        subjectIds: [],
        subjectType: 'User',
      };
      await markInitialized();
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function loadPolicyOptions() {
  try {
    const policies = await aiQuotaPolicyOptions();
    policyOptions.value = (policies ?? []).map((policy) => ({
      label: t('pages.ai-quota.policyOptionLabel', {
        call: policy.dailyCallLimit,
        name: policy.name,
        token: policy.dailyTokenLimit,
      }),
      value: String(policy.id),
    }));
  } catch (error) {
    console.error(error);
  }
}

async function loadModelOptions() {
  try {
    const result = await aiModelList({
      modelType: 'Chat',
      pageNum: 1,
      pageSize: 200,
    });
    modelOptions.value = (result.rows ?? []).map((item) => ({
      label: `${item.displayName}（${item.modelKey}）`,
      value: item.modelKey,
    }));
  } catch (error) {
    console.error(error);
  }
}

/** 切换主体类型后已选主体不再适用，必须清空避免拿用户 ID 去绑角色 */
function handleSubjectTypeChange() {
  formData.value.subjectIds = [];
}

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const result = await aiQuotaBatch({
      modelKey: formData.value.modelKey || '',
      onConflict: formData.value.onConflict,
      policyId: formData.value.policyId,
      subjectIds: formData.value.subjectIds,
      subjectType: formData.value.subjectType,
    });
    window.message?.success?.(
      t('pages.ai-quota.batchResult', {
        created: result.created,
        overwritten: result.overwritten,
        skipped: result.skipped,
      }),
    );
    resetInitialized();
    emit('reload');
    await modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

function handleClosed() {
  formData.value = { onConflict: 'skip', subjectIds: [], subjectType: 'User' };
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="t('pages.ai-quota.batchTitle')" :width="720">
    <Form
      ref="formInstance"
      :label-col="formLabelCol(120)"
      :model="formData"
      class="grid grid-cols-1 gap-x-4 lg:grid-cols-2"
    >
      <FormItem
        class="col-span-1 lg:col-span-2"
        :label="t('pages.ai-quota.subjectTypeLabel')"
      >
        <RadioGroup
          v-model:value="formData.subjectType"
          :options="subjectTypeOptions"
          @change="handleSubjectTypeChange"
        />
      </FormItem>
      <FormItem
        class="col-span-1 lg:col-span-2"
        :label="t('pages.ai-quota.subjectLabel')"
        :rules="formRules.subjectIds"
        name="subjectIds"
      >
        <QuotaSubjectField
          v-model="formData.subjectIds"
          multiple
          :subject-type="formData.subjectType"
        />
      </FormItem>
      <FormItem
        class="col-span-1 lg:col-span-2"
        :label="t('pages.ai-quota.modelLabel')"
        name="modelKey"
      >
        <Select
          v-model:value="formData.modelKey"
          allow-clear
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="modelOptions"
          :placeholder="t('pages.ai-quota.modelPlaceholder')"
        />
        <div class="text-muted-foreground mt-1 text-xs">
          {{ t('pages.ai-quota.modelWildcardHint') }}
        </div>
      </FormItem>
      <FormItem
        class="col-span-1 lg:col-span-2"
        :label="t('pages.ai-quota.policyLabel')"
        :rules="formRules.policyId"
        name="policyId"
      >
        <Select
          v-model:value="formData.policyId"
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="policyOptions"
          :placeholder="t('pages.ai-quota.policyPlaceholder')"
        />
      </FormItem>
      <FormItem
        class="col-span-1 lg:col-span-2"
        :label="t('pages.ai-quota.batchConflict')"
      >
        <RadioGroup
          v-model:value="formData.onConflict"
          :options="conflictOptions"
        />
      </FormItem>
      <Alert
        class="col-span-1 mb-2 lg:col-span-2"
        :message="t('pages.ai-quota.batchHint')"
        type="info"
      />
    </Form>
  </BasicModal>
</template>
