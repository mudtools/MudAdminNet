<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { AiQuotaBo, AiQuotaTargetType } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiModelList } from '@/api/ai/model';
import { aiQuotaAdd, aiQuotaInfo, aiQuotaUpdate } from '@/api/ai/quota';
import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect, useVbenModal } from '@/components';
import {
  FormInputNumber as InputNumber,
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { cloneDeep, getPopupContainer } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { formLabelCol } from '@mud/foundation';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 选择器与部门树组件取值为字符串主键，与后端 number|string 兼容 */
type FormData = Omit<AiQuotaBo, 'targetId'> & { targetId?: string };

interface ModalData {
  id?: ID;
  targetType?: AiQuotaTargetType;
}

const isUpdate = ref(false);
const targetType = ref<AiQuotaTargetType>('User');
const title = computed(() =>
  isUpdate.value
    ? t('pages.ai-quota.modalEditTitle')
    : t('pages.ai-quota.modalAddTitle'),
);

function getDefaultValues(): FormData {
  return {
    dailyCallLimit: 0,
    dailyTokenLimit: 0,
    id: undefined,
    modelKey: '',
    remark: '',
    targetId: undefined,
    targetType: 'User',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const userSource = createUserSelectorSource();

/** 对话模型下拉（后端只接受 Chat 模型的额度配置） */
const modelOptions = ref<{ label: string; value: string }[]>([]);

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
    // 模型清单读取失败不阻断表单：用户仍可选「全部模型」通配
    console.error(error);
  }
}

/** 次数与 token 至少填写一项，否则这条配置没有任何约束意义 */
function validateLimits() {
  const calls = Number(formData.value.dailyCallLimit ?? 0);
  const tokens = Number(formData.value.dailyTokenLimit ?? 0);
  return calls > 0 || tokens > 0
    ? Promise.resolve()
    : Promise.reject(new Error(t('pages.ai-quota.limitRequired')));
}

const formRules = computed<AntdFormRules<FormData>>(() => ({
  dailyCallLimit: [{ validator: validateLimits }],
  dailyTokenLimit: [{ validator: validateLimits }],
  targetId: [
    {
      message: t(
        targetType.value === 'User'
          ? 'pages.ai-quota.userTargetRequired'
          : 'pages.ai-quota.deptTargetRequired',
      ),
      required: true,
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

    const data = (await modalApi.getData()) as ModalData;
    targetType.value = data.targetType ?? 'User';
    isUpdate.value = Boolean(data.id);
    await loadModelOptions();

    if (isUpdate.value && data.id) {
      const detail = await aiQuotaInfo(data.id);
      formData.value = {
        dailyCallLimit: detail.dailyCallLimit ?? 0,
        dailyTokenLimit: detail.dailyTokenLimit ?? 0,
        id: detail.id,
        modelKey: detail.modelKey ?? '',
        remark: detail.remark ?? '',
        targetId: detail.targetId != null ? String(detail.targetId) : undefined,
        targetType: detail.targetType as AiQuotaTargetType,
      };
    } else {
      formData.value = { ...getDefaultValues(), targetType: targetType.value };
    }
    await markInitialized();

    modalApi.modalLoading(false);
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data: AiQuotaBo = {
      ...cloneDeep(formData.value),
      // 通配统一提交空串，与后端存储口径一致
      modelKey: formData.value.modelKey || '',
      targetType: targetType.value,
    };
    await (isUpdate.value ? aiQuotaUpdate(data) : aiQuotaAdd(data));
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
  formData.value = getDefaultValues();
  targetType.value = 'User';
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="720">
    <Form
      ref="formInstance"
      :label-col="formLabelCol(140)"
      :model="formData"
      class="grid grid-cols-1 gap-x-4 lg:grid-cols-2"
    >
      <FormItem :label="t('pages.ai-quota.targetTypeLabel')">
        <span class="text-muted-foreground">
          {{
            t(
              targetType === 'User'
                ? 'pages.ai-quota.tabUser'
                : 'pages.ai-quota.tabDept',
            )
          }}
        </span>
      </FormItem>
      <FormItem
        :label="
          t(
            targetType === 'User'
              ? 'pages.ai-quota.userTargetLabel'
              : 'pages.ai-quota.deptTargetLabel',
          )
        "
        :rules="formRules.targetId"
        name="targetId"
      >
        <SelectorField
          v-if="targetType === 'User'"
          v-model="formData.targetId"
          :columns="userSelectorColumns(t)"
          :labels="userSelectorLabels(t)"
          :placeholder="t('pages.ai-quota.userTargetPlaceholder')"
          :source="userSource"
          :status-options="userStatusOptions(t)"
          :title="t('pages.ai-quota.userTargetLabel')"
        />
        <DeptTreeSelect
          v-else
          v-model:value="formData.targetId"
          :api="getDeptTree"
          :placeholder="t('pages.ai-quota.deptTargetPlaceholder')"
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
        :label="t('pages.ai-quota.callLimitLabel')"
        :rules="formRules.dailyCallLimit"
        name="dailyCallLimit"
      >
        <InputNumber
          v-model:value="formData.dailyCallLimit"
          class="w-full"
          :max="100000"
          :min="0"
          :precision="0"
        />
      </FormItem>
      <FormItem
        :label="t('pages.ai-quota.tokenLimitLabel')"
        :rules="formRules.dailyTokenLimit"
        name="dailyTokenLimit"
      >
        <InputNumber
          v-model:value="formData.dailyTokenLimit"
          class="w-full"
          :max="100000000"
          :min="0"
          :precision="0"
        />
      </FormItem>
      <div class="text-muted-foreground -mt-2 mb-2 text-xs lg:col-span-2">
        {{ t('pages.ai-quota.limitHint') }}
      </div>
      <FormItem
        class="col-span-1 lg:col-span-2"
        :label="t('pages.ai-quota.remarkLabel')"
        name="remark"
      >
        <TextArea
          v-model:value="formData.remark"
          allow-clear
          :maxlength="500"
          :rows="3"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
