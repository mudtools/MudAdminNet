<!--
  单据规则编辑对话框：规则元信息 + 分段模板编辑。
  规则编码创建后不可改；编号试算只针对已保存规则（未保存时展示详情自带示例值）。
  基本信息标签页：短字段两列并排，长选项（时区）独占一行；编号模板（含示例值）单独一页。
  两页高度统一固定为 50vh，弹窗自身不滚动；编号模板页只有分段列表是滚动区。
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
import { getRuntimeTimeZone, TimeZoneSelect, useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { Alert, Form, FormItem, RadioGroup, TabPane, Tabs } from 'antdv-next';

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
    // 默认取前端运行时所在时区；清空则跟随后端系统默认时区（Display:TimeZone）
    timeZone: getRuntimeTimeZone(),
    status: '0',
    sort: 1,
    remark: '',
    version: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
// 当前标签页：基本信息 / 编号模板；模板校验失败时自动切回模板页提示
const activeTab = ref<'basic' | 'template'>('basic');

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
  segments: [{ required: true, type: 'array', message: '请至少配置一个分段' }],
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

const [BasicModal, modalApi] = useVbenModal({
  // 禁用内容区外层滚动：弹窗自身不出滚动条，滚动只发生在标签页内部的滚动容器
  // （标签页内容固定 50vh，加上导航与内边距仍小于内容区 70vh 上限，不会被裁切）
  contentClass: 'overflow-hidden',
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    const { id } = modalApi.getData() as { id?: number | string };
    isUpdate.value = !!id;
    activeTab.value = 'basic';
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
    modalApi.modalLoading(false);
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
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    await (isUpdate.value ? billRuleUpdate(data) : billRuleAdd(data));
    resetInitialized();
    emit('reload');
    modalApi.close();
  } catch (error) {
    // 编号模板在另一个标签页，校验失败时切过去让用户直接看到错误
    const errorFields = (
      error as { errorFields?: { name: (number | string)[] }[] }
    )?.errorFields;
    if (errorFields?.some((item) => item.name?.[0] === 'segments')) {
      activeTab.value = 'template';
    }
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  activeTab.value = 'basic';
  previewCode.value = undefined;
  previewMissing.value = [];
  formInstance.value?.resetFields();
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title" :width="840">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <Tabs v-model:active-key="activeTab">
        <TabPane key="basic" tab="基本信息" :force-render="true">
          <div class="h-[50vh] overflow-y-auto pt-2 pr-1">
            <div class="grid grid-cols-1 gap-x-6 md:grid-cols-2">
              <FormItem
                class="min-w-0"
                label="规则编码"
                name="ruleCode"
                :rules="formRules.ruleCode"
              >
                <Input
                  allow-clear
                  class="w-full"
                  :disabled="isUpdate"
                  placeholder="字母开头，如 TEST_LEAVE"
                  v-model:value="formData.ruleCode"
                />
              </FormItem>
              <FormItem
                class="min-w-0"
                label="规则名称"
                name="ruleName"
                :rules="formRules.ruleName"
              >
                <Input
                  allow-clear
                  class="w-full"
                  v-model:value="formData.ruleName"
                />
              </FormItem>
              <FormItem class="min-w-0" label="分类" name="category">
                <Select
                  allow-clear
                  class="w-full"
                  :options="getDictOptions(DictEnum.BILL_RULE_CATEGORY)"
                  v-model:value="formData.category"
                />
              </FormItem>
              <FormItem
                class="min-w-0"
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
              <FormItem
                class="min-w-0 md:col-span-2"
                extra="清空表示跟随系统默认时区"
                label="时区"
                name="timeZone"
              >
                <TimeZoneSelect class="w-full" v-model="formData.timeZone" />
              </FormItem>
              <FormItem
                class="min-w-0"
                label="状态"
                name="status"
                :rules="formRules.status"
              >
                <RadioGroup
                  button-style="solid"
                  option-type="button"
                  :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
                  v-model:value="formData.status"
                />
              </FormItem>
              <FormItem class="min-w-0" label="排序" name="sort">
                <InputNumber
                  :min="0"
                  :precision="0"
                  :style="{ width: '100%' }"
                  v-model:value="formData.sort"
                />
              </FormItem>
            </div>

            <FormItem class="mt-6 mb-0" label="备注" name="remark">
              <TextArea
                allow-clear
                class="w-full"
                :maxlength="500"
                :rows="5"
                v-model:value="formData.remark"
              />
            </FormItem>
          </div>
        </TabPane>

        <TabPane key="template" tab="编号模板" :force-render="true">
          <div class="flex h-[50vh] flex-col gap-3 pt-2 pr-1">
            <FormItem
              class="mb-0"
              label="编号模板"
              name="segments"
              :rules="formRules.segments"
            >
              <!-- 分段列表是本页唯一滚动区域：高度=标签页高度-示例值区，避免弹窗整体滚动 -->
              <div
                class="max-h-[calc(50vh-140px)] min-h-24 overflow-y-auto pr-1"
              >
                <SegmentEditor v-model="formData.segments" />
              </div>
            </FormItem>

            <FormItem class="mb-0" label="示例值">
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
          </div>
        </TabPane>
      </Tabs>
    </Form>
  </BasicModal>
</template>
