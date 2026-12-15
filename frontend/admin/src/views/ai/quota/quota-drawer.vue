<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AiQuotaBo, AiQuotaTargetType } from '@mud/contracts/ai';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiModelList } from '@/api/ai/model';
import { aiQuotaAdd, aiQuotaInfo, aiQuotaUpdate } from '@/api/ai/quota';
import { getDeptTree } from '@/api/system/user';
import { DeptTreeSelect, useVbenDrawer } from '@/components';
import {
  createUserSelectorSource,
  userSelectorColumns,
} from '@/components/selectors';
import { formLabelCol } from '@mud/foundation';
import { SelectorField } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import {
  Form,
  FormItem,
  InputNumber,
  message,
  Select,
  TextArea,
} from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface DrawerData {
  id?: ID;
  targetType?: AiQuotaTargetType;
}

const isUpdate = ref(false);
const targetType = ref<AiQuotaTargetType>('User');
const title = computed(() =>
  isUpdate.value
    ? t('pages.ai-quota.drawerEditTitle')
    : t('pages.ai-quota.drawerAddTitle'),
);

function getDefaultValues(): AiQuotaBo {
  return {
    dailyCallLimit: 0,
    dailyTokenLimit: 0,
    id: undefined,
    modelKey: '',
    remark: '',
    targetType: 'User',
  };
}

const formData = ref<AiQuotaBo>(getDefaultValues());
const formInstance = ref<FormInstance>();
// 选择器/部门树组件取值为字符串主键，与后端 number|string 兼容
const targetId = ref<string>();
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

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = (await drawerApi.getData()) as DrawerData;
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
        targetType: detail.targetType,
      };
      targetId.value =
        detail.targetId != null ? String(detail.targetId) : undefined;
    } else {
      formData.value = { ...getDefaultValues(), targetType: targetType.value };
    }
  },
});

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    if (!targetId.value) {
      message.warning(
        t(
          targetType.value === 'User'
            ? 'pages.ai-quota.userTargetRequired'
            : 'pages.ai-quota.deptTargetRequired',
        ),
      );
      return;
    }
    if (
      (formData.value.dailyCallLimit ?? 0) <= 0 &&
      (formData.value.dailyTokenLimit ?? 0) <= 0
    ) {
      message.warning(t('pages.ai-quota.limitRequired'));
      return;
    }
    await formInstance.value?.validate();
    const payload: AiQuotaBo = {
      ...formData.value,
      // 通配统一提交空串，与后端存储口径一致
      modelKey: formData.value.modelKey || '',
      targetId: targetId.value,
      targetType: targetType.value,
    };
    await (isUpdate.value ? aiQuotaUpdate(payload) : aiQuotaAdd(payload));
    emit('reload');
    drawerApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    drawerApi.lock(false);
  }
}

function handleClosed() {
  formData.value = getDefaultValues();
  targetId.value = undefined;
  formInstance.value?.resetFields();
}
</script>

<template>
  <BasicDrawer :title="title" :size="640">
    <Form
      ref="formInstance"
      :label-col="formLabelCol(140)"
      :model="formData"
      class="grid grid-cols-1 gap-x-4 lg:grid-cols-2"
    >
      <FormItem :label="t('pages.ai-quota.targetTypeLabel')">
        <span class="text-muted-foreground">{{
          t(
            targetType === 'User'
              ? 'pages.ai-quota.tabUser'
              : 'pages.ai-quota.tabDept',
          )
        }}</span>
      </FormItem>
      <FormItem
        :label="
          t(
            targetType === 'User'
              ? 'pages.ai-quota.userTargetLabel'
              : 'pages.ai-quota.deptTargetLabel',
          )
        "
      >
        <SelectorField
          v-if="targetType === 'User'"
          v-model="targetId"
          :columns="userSelectorColumns(t)"
          :placeholder="t('pages.ai-quota.userTargetPlaceholder')"
          :source="userSource"
          :title="t('pages.ai-quota.userTargetLabel')"
        />
        <DeptTreeSelect
          v-else
          v-model:value="targetId"
          :api="getDeptTree"
          class="w-full"
        />
      </FormItem>
      <FormItem
        class="lg:col-span-2"
        :label="t('pages.ai-quota.modelLabel')"
        name="modelKey"
      >
        <Select
          v-model:value="formData.modelKey"
          allow-clear
          class="w-full"
          :options="modelOptions"
          :placeholder="t('pages.ai-quota.modelPlaceholder')"
        />
        <div class="text-muted-foreground mt-1 text-xs">
          {{ t('pages.ai-quota.modelWildcardHint') }}
        </div>
      </FormItem>
      <FormItem
        :label="t('pages.ai-quota.callLimitLabel')"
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
        class="lg:col-span-2"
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
  </BasicDrawer>
</template>
