<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { AiQuotaSubjectType } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiModelList } from '@/api/ai/model';
import {
  aiQuotaAdd,
  aiQuotaInfo,
  aiQuotaPolicyOptions,
  aiQuotaUpdate,
} from '@/api/ai/quota';
import { useVbenModal } from '@/components';
import { FormSelect as Select } from '@/components/global/form';
import { getPopupContainer } from '@/utils';
import { dictLabel, getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, formLabelCol } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem } from 'antdv-next';

import QuotaSubjectField from './quota-subject-field.vue';

/**
 * 单条额度绑定：新增时可选主体与模型；编辑时主体与模型参与唯一索引，
 * 只读展示、仅允许换策略（换主体/模型请解绑后重新绑定）。
 */
const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface ModalData {
  id?: ID;
  subjectType?: AiQuotaSubjectType;
}

interface FormData {
  /** 新增：模型标识（空 = 通配）；编辑：只读回显 */
  modelKey?: string;
  policyId?: string;
  subjectId?: string;
  subjectName?: string;
  subjectType: AiQuotaSubjectType;
}

const isUpdate = ref(false);
const editingId = ref<ID>();
const formInstance = ref<FormInstance>();
const formData = ref<FormData>({ subjectType: 'User' });
/** 主体类型只读文案取字典 */
const subjectTypeOptions = computed(() =>
  getDictOptions(DictEnum.AI_QUOTA_SUBJECT_TYPE),
);
const policyOptions = ref<{ label: string; value: string }[]>([]);
const modelOptions = ref<{ label: string; value: string }[]>([]);

const title = computed(() =>
  isUpdate.value
    ? t('pages.ai-quota.assignmentEditTitle')
    : t('pages.ai-quota.assignmentAddTitle'),
);

const isGlobal = computed(() => formData.value.subjectType === 'Global');

function getDefaultValues(): FormData {
  return {
    modelKey: '',
    policyId: undefined,
    subjectId: undefined,
    subjectName: undefined,
    subjectType: 'User',
  };
}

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

/** 对话模型下拉（额度只约束对话模型；通配不选即可） */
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
    // 模型清单读取失败不阻断表单：仍可选「全部模型」通配
    console.error(error);
  }
}

const formRules = computed<AntdFormRules<FormData>>(() => ({
  policyId: [{ message: t('pages.ai-quota.policyRequired'), required: true }],
  subjectId: [
    {
      message: t('pages.ai-quota.subjectRequired'),
      required: !isGlobal.value,
    },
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
      const data = (await modalApi.getData()) as ModalData;
      isUpdate.value = Boolean(data.id);
      editingId.value = data.id;
      await loadPolicyOptions();
      if (isUpdate.value && data.id) {
        const detail = await aiQuotaInfo(data.id);
        formData.value = {
          modelKey: detail.modelKey ?? '',
          policyId: String(detail.policyId),
          subjectId: String(detail.subjectId),
          subjectName:
            detail.subjectType === 'Global'
              ? t('pages.ai-quota.globalDefault')
              : (detail.subjectName ?? String(detail.subjectId)),
          subjectType: detail.subjectType as AiQuotaSubjectType,
        };
      } else {
        await loadModelOptions();
        formData.value = {
          ...getDefaultValues(),
          subjectType: data.subjectType ?? 'User',
        };
      }
      await markInitialized();
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    if (isUpdate.value) {
      await aiQuotaUpdate({
        id: editingId.value as string,
        policyId: formData.value.policyId,
      });
    } else {
      await aiQuotaAdd({
        modelKey: formData.value.modelKey || '',
        policyId: formData.value.policyId,
        subjectId: isGlobal.value ? 0 : (formData.value.subjectId as string),
        subjectType: formData.value.subjectType,
      });
    }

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
  editingId.value = undefined;
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="680">
    <Form
      ref="formInstance"
      :label-col="formLabelCol(120)"
      :model="formData"
      class="grid grid-cols-1 gap-x-4 lg:grid-cols-2"
    >
      <FormItem :label="t('pages.ai-quota.subjectTypeLabel')">
        <span class="text-muted-foreground">
          {{ dictLabel(subjectTypeOptions, formData.subjectType) }}
        </span>
      </FormItem>
      <FormItem
        v-if="!isGlobal"
        :label="t('pages.ai-quota.subjectLabel')"
        :rules="formRules.subjectId"
        name="subjectId"
      >
        <span v-if="isUpdate" class="text-muted-foreground">
          {{ formData.subjectName }}
        </span>
        <QuotaSubjectField
          v-else
          v-model="formData.subjectId"
          :subject-type="formData.subjectType"
        />
      </FormItem>
      <FormItem
        class="col-span-1 lg:col-span-2"
        :label="t('pages.ai-quota.modelLabel')"
        name="modelKey"
      >
        <span v-if="isUpdate" class="text-muted-foreground">
          {{ formData.modelKey || t('pages.ai-quota.wildcardModel') }}
        </span>
        <Select
          v-else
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
      <Alert
        v-if="policyOptions.length === 0"
        class="col-span-1 mb-2 lg:col-span-2"
        :message="t('pages.ai-quota.policyEmptyHint')"
        type="warning"
      />
    </Form>
  </BasicModal>
</template>
