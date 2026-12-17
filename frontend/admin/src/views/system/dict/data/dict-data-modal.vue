<script setup lang="ts">
import type { DictData } from '@/api/system/dict/dict-data-model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  dictDataAdd,
  dictDataUpdate,
  dictDetailInfo,
} from '@/api/system/dict/dict-data';
import { useVbenModal } from '@/components';
import { tagTypes } from '@/components/dict';
import {
  FormInput as Input,
  FormInputNumber as InputNumber,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { useDictStore } from '@/stores/dict';
import { cloneDeep } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL, isRegisteredDictType } from '@mud/foundation';
import { Form, FormItem } from 'antdv-next';

import TagStylePicker from './tag-style-picker.vue';

const emit = defineEmits<{ reload: [] }>();

interface ModalProps {
  dictCode?: number | string;
  dictType: string;
}

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

type FormData = Partial<DictData>;

function getDefaultValues(): FormData {
  return {
    cssClass: '',
    dictCode: undefined,
    dictLabel: '',
    dictSort: 1,
    dictType: '',
    dictValue: '',
    listClass: undefined,
    remark: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formTooltips = computed(() => ({
  cssClass: $t('pages.system.dict.data.cssClassTooltip'),
  dictValue: $t('pages.system.dict.data.dictValueProtectedTooltip'),
}));

/** 已登记类型的字典值是协议真值，编辑时锁定键值 */
const valueLocked = computed(
  () => isUpdate.value && isRegisteredDictType(formData.value.dictType ?? ''),
);

const formRules = ref<AntdFormRules<FormData>>({
  dictLabel: [{ required: true, message: $t('ui.formRules.required') }],
  dictSort: [{ required: true, message: $t('ui.formRules.required') }],
  dictValue: [{ required: true, message: $t('ui.formRules.required') }],
});

/**
 * 标签样式选择器
 * default: 预设标签样式
 * custom: 自定义标签样式
 */
type SelectType = 'custom' | 'default';
const selectType = ref<SelectType>('default');
/**
 * 根据标签样式判断是自定义还是默认
 * @param listClass 标签样式
 */
function setupSelectType(listClass: string) {
  // 判断是自定义还是预设
  const isDefault = Reflect.has(tagTypes, listClass);
  selectType.value = isDefault ? 'default' : 'custom';
}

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

    const { dictCode, dictType } = modalApi.getData() as ModalProps;
    isUpdate.value = !!dictCode;
    formData.value.dictType = dictType;

    if (dictCode && isUpdate.value) {
      const record = await dictDetailInfo(dictCode);
      setupSelectType(record.listClass ?? '');
      formData.value = {
        ...getDefaultValues(),
        ...record,
        cssClass: record.cssClass ?? '',
        listClass: record.listClass || undefined,
        remark: record.remark ?? '',
      };
    }
    await markInitialized();

    modalApi.modalLoading(false);
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    // 需要置空的情况 undefined不会提交给后端 需要改为空字符串
    if (!data.listClass) {
      data.listClass = '';
    }
    await (isUpdate.value ? dictDataUpdate(data) : dictDataAdd(data));
    // 字典变更后清掉浏览器内存缓存，当前会话无需刷新即可看到最新文案/颜色
    useDictStore().invalidateDict(data.dictType ?? '');
    resetInitialized();
    emit('reload');
    modalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  selectType.value = 'default';
  resetInitialized();
}

/**
 * 取消标签选中 必须设置为undefined才行
 */
function handleDeSelect() {
  formData.value.listClass = undefined;
}
</script>

<template>
  <BasicModal :title="title" :width="600">
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem :label="$t('pages.system.dict.data.dictType')" name="dictType">
        <Input disabled class="w-full" v-model:value="formData.dictType" />
      </FormItem>
      <FormItem :label="$t('pages.system.dict.data.tagStyle')" name="listClass">
        <TagStylePicker
          v-model:value="formData.listClass"
          v-model:select-type="selectType"
          @deselect="handleDeSelect"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dict.data.dataLabel')"
        name="dictLabel"
        :rules="formRules.dictLabel"
      >
        <Input allow-clear class="w-full" v-model:value="formData.dictLabel" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dict.data.dataValue')"
        name="dictValue"
        :tooltip="valueLocked ? formTooltips.dictValue : undefined"
        :rules="formRules.dictValue"
      >
        <Input
          allow-clear
          class="w-full"
          :disabled="valueLocked"
          v-model:value="formData.dictValue"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dict.data.cssClass')"
        name="cssClass"
        :tooltip="formTooltips.cssClass"
      >
        <TextArea
          :rows="4"
          allow-clear
          class="w-full"
          :placeholder="$t('pages.system.dict.data.cssClassPlaceholder')"
          v-model:value="formData.cssClass"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dict.data.displaySort')"
        name="dictSort"
        :rules="formRules.dictSort"
      >
        <InputNumber class="w-full" v-model:value="formData.dictSort" />
      </FormItem>
      <FormItem :label="$t('pages.system.dict.data.remark')" name="remark">
        <TextArea
          :rows="4"
          allow-clear
          class="w-full"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
