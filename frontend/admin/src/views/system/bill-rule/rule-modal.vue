<!--
  单据规则编辑抽屉：规则元信息 + 分段模板编辑。
  规则编码创建后不可改；编号试算只针对已保存规则（未保存时展示详情自带示例值）。
-->
<script setup lang="ts">
import type { SysBillRule } from '@/api/system/bill-rule/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  billRuleAdd,
  billRuleInfo,
  billRulePreview,
  billRuleUpdate,
} from '@/api/system/bill-rule';
import { useVbenDrawer } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { DictEnum } from '@/constants';
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { Alert, Form, FormItem, RadioGroup } from 'antdv-next';

import SegmentEditor from './segment-editor.vue';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

type FormData = Partial<SysBillRule>;

function getDefaultValues(): FormData {
  return {
    id: undefined,
    ruleCode: '',
    ruleName: '',
    category: '',
    segments: [],
    uniqueFlag: 'N',
    timeZone: '',
    status: '0',
    sort: 1,
    remark: '',
    version: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formRules = ref<AntdFormRules<FormData>>({
  ruleCode: [
    { required: true, message: $t('ui.formRules.required') },
    {
      pattern: /^[A-Za-z][\w]{2,63}$/,
      message: '必须以字母开头，仅允许字母/数字/下划线，长度 3–64',
    },
  ],
  ruleName: [
    { required: true, message: $t('ui.formRules.required') },
    { max: 100, message: '规则名称不能超过 100 个字符' },
  ],
  segments: [
    { required: true, type: 'array', message: '请至少配置一个分段' },
  ],
  uniqueFlag: [{ required: true, message: $t('ui.formRules.required') }],
  status: [{ required: true, message: $t('ui.formRules.required') }],
});

const previewCode = ref<string>();
const previewMissing = ref<string[]>([]);
const previewLoading = ref(false);
const previewMessage = computed(() => {
  if (!previewCode.value) {
    return '保存后可在列表中查看示例值';
  }
  const missing = previewMissing.value.length
    ? `；缺失变量：${previewMissing.value.join('、')}`
    : '';
  return `示例值（不占用号）：${previewCode.value}${missing}`;
});

function customFormValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: customFormValueGetter,
    currentGetter: customFormValueGetter,
  },
);

const [BasicDrawer, drawerApi] = useVbenDrawer({
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    drawerApi.drawerLoading(true);
    const { id } = drawerApi.getData() as { id?: number | string };
    isUpdate.value = !!id;
    previewCode.value = undefined;
    previewMissing.value = [];
    if (isUpdate.value && id) {
      const record = await billRuleInfo(id);
      formData.value = {
        ...getDefaultValues(),
        ...record,
        category: record.category ?? '',
        segments: record.segments ?? [],
        timeZone: record.timeZone ?? '',
        remark: record.remark ?? '',
      };
      previewCode.value = record.example ?? undefined;
    }
    await markInitialized();
    drawerApi.drawerLoading(false);
  },
});

async function handlePreview() {
  if (!formData.value.ruleCode) {
    return;
  }
  previewLoading.value = true;
  try {
    const result = await billRulePreview({
      ruleCode: formData.value.ruleCode,
      variables: {},
    });
    previewCode.value = result.code ?? '';
    previewMissing.value = result.missingVariables ?? [];
  } finally {
    previewLoading.value = false;
  }
}

async function handleConfirm() {
  try {
    drawerApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    await (isUpdate.value ? billRuleUpdate(data) : billRuleAdd(data));
    resetInitialized();
    emit('reload');
    drawerApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    drawerApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  previewCode.value = undefined;
  previewMissing.value = [];
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicDrawer :title="title" :size="760">
    <Form
      ref="formInstance"
      :model="formData"
      :label-col="{ style: { width: '90px' } }"
    >
      <FormItem label="规则编码" name="ruleCode" :rules="formRules.ruleCode">
        <Input
          allow-clear
          class="w-full"
          :disabled="isUpdate"
          placeholder="字母开头，如 TEST_LEAVE"
          v-model:value="formData.ruleCode"
        />
      </FormItem>
      <FormItem label="规则名称" name="ruleName" :rules="formRules.ruleName">
        <Input allow-clear class="w-full" v-model:value="formData.ruleName" />
      </FormItem>
      <FormItem label="分类" name="category">
        <Select
          allow-clear
          class="w-full"
          :options="getDictOptions(DictEnum.BILL_RULE_CATEGORY)"
          v-model:value="formData.category"
        />
      </FormItem>
      <FormItem
        label="要求唯一"
        name="uniqueFlag"
        :rules="formRules.uniqueFlag"
      >
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_YES_NO)"
          v-model:value="formData.uniqueFlag"
        />
      </FormItem>
      <FormItem label="时区" name="timeZone">
        <Input
          allow-clear
          class="w-full"
          placeholder="留空使用系统默认时区，如 Asia/Shanghai"
          v-model:value="formData.timeZone"
        />
      </FormItem>
      <FormItem label="状态" name="status" :rules="formRules.status">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
          v-model:value="formData.status"
        />
      </FormItem>
      <FormItem label="排序" name="sort">
        <InputNumber
          :min="0"
          :precision="0"
          :style="{ width: '100%' }"
          v-model:value="formData.sort"
        />
      </FormItem>

      <FormItem label="编号模板" name="segments" :rules="formRules.segments">
        <SegmentEditor v-model="formData.segments" />
      </FormItem>

      <FormItem label="示例值">
        <div class="flex w-full flex-col gap-2">
          <Alert :message="previewMessage" type="info" show-icon />
          <a-button
            :disabled="!isUpdate || !formData.ruleCode"
            :loading="previewLoading"
            size="small"
            @click="handlePreview"
          >
            按已保存模板试算
          </a-button>
        </div>
      </FormItem>

      <FormItem label="备注" name="remark">
        <TextArea
          allow-clear
          class="w-full"
          :maxlength="500"
          :rows="3"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>
  </BasicDrawer>
</template>
