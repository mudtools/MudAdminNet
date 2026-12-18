<script setup lang="ts">
import type { ID } from '@/api/common';
import type { DictType } from '@/api/system/dict/dict-type-model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  dictTypeAdd,
  dictTypeInfo,
  dictTypeUpdate,
} from '@/api/system/dict/dict-type';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { useDictStore } from '@/stores/dict';
import { cloneDeep } from '@/utils';
import { useBeforeCloseDiff } from '@/utils/popup';
import { FORM_LABEL_COL, isRegisteredDictType } from '@mud/foundation';
import { Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

type FormData = Partial<DictType>;

function getDefaultValues(): FormData {
  return {
    dictId: undefined,
    dictName: '',
    dictType: '',
    remark: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

/** 已登记类型的字典类型名是前后端协议真值，编辑时锁定，避免 DictEnum 映射失效 */
const typeLocked = computed(
  () => isUpdate.value && isRegisteredDictType(formData.value.dictType ?? ''),
);

const formTooltips = computed(() => ({
  dictType: typeLocked.value
    ? $t('pages.system.dict.type.typeProtectedTooltip')
    : $t('pages.system.dict.type.tooltipDictType'),
}));

const formRules = ref<AntdFormRules<FormData>>({
  dictName: [{ required: true, message: $t('ui.formRules.required') }],
  dictType: [
    {
      required: true,
      message: $t('ui.formRules.required'),
    },
    {
      message: $t('pages.system.dict.type.typePattern'),
      pattern: /^[a-z_]+$/i,
    },
  ],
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
  fullscreenButton: false,
  onBeforeClose,
  onClosed: handleClosed,
  onConfirm: handleConfirm,
  onOpenChange: async (isOpen) => {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);

    const { id } = modalApi.getData() as { id?: ID };
    isUpdate.value = !!id;
    if (isUpdate.value && id) {
      const record = await dictTypeInfo(id);
      formData.value = {
        ...getDefaultValues(),
        ...record,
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
    await (isUpdate.value ? dictTypeUpdate(data) : dictTypeAdd(data));
    // 类型可能被改名/新增，直接整体重置字典缓存
    useDictStore().resetCache();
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
  resetInitialized();
}
</script>

<template>
  <BasicModal :title="title">
    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <FormItem
        :label="$t('pages.system.dict.type.name')"
        name="dictName"
        :rules="formRules.dictName"
      >
        <Input allow-clear class="w-full" v-model:value="formData.dictName" />
      </FormItem>
      <FormItem
        :label="$t('pages.system.dict.type.type')"
        name="dictType"
        :rules="formRules.dictType"
        :tooltip="formTooltips.dictType"
      >
        <Input
          allow-clear
          class="w-full"
          :disabled="typeLocked"
          v-model:value="formData.dictType"
        />
      </FormItem>
      <FormItem :label="$t('pages.system.dict.type.remark')" name="remark">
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
