<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { computed, ref } from 'vue';

import { spelAdd, spelInfo, spelUpdate } from '@/api/workflow/spel';
import { useVbenModal } from '@/components';
import {
  FormInput as Input,
  FormTextArea as Textarea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { cloneDeep } from '@/utils';
import { getDictOptions } from '@/utils/dict';
import { useBeforeCloseDiff } from '@/utils/popup';
import { DictEnum, FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, RadioGroup } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();
const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData {
  componentName?: string;
  id?: ID;
  methodName?: string;
  methodParams?: string;
  remark?: string;
  status?: string;
  viewSpel?: string;
}

function getDefaultValues(): FormData {
  return {
    componentName: '',
    id: undefined,
    methodName: '',
    methodParams: '',
    remark: '',
    status: '0',
    viewSpel: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formRules = ref<AntdFormRules<FormData>>({
  viewSpel: [{ required: true, message: $t('ui.formRules.required') }],
});

function formValueGetter() {
  return JSON.stringify(formData.value);
}

const { onBeforeClose, markInitialized, resetInitialized } = useBeforeCloseDiff(
  {
    initializedGetter: formValueGetter,
    currentGetter: formValueGetter,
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
    const { id } = modalApi.getData() as { id?: ID };
    isUpdate.value = !!id;

    // 更新 && 赋值
    if (isUpdate.value && id) {
      const record = await spelInfo(id);
      formData.value = {
        ...getDefaultValues(),
        ...record,
      };
    }
    await markInitialized();
    modalApi.modalLoading(false);
  },
});

async function handleConfirm() {
  try {
    modalApi.lock(true);
    try {
      await formInstance.value?.validate();
    } catch {
      return;
    }
    const data = cloneDeep(formData.value);
    await (isUpdate.value ? spelUpdate(data) : spelAdd(data));
    resetInitialized();
    emit('reload');
    await modalApi.close();
  } catch (error) {
    if (error instanceof Error) {
      window.message.error(
        error.message || $t('pages.workflow.spel.submitFailed'),
      );
    }
  } finally {
    modalApi.lock(false);
  }
}

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
  resetInitialized();
}

const viewSpEL = ref('');

function genSpel(
  _changedValues: Record<string, any>,
  values: Record<string, any>,
) {
  // 组件/方法+参数
  if (!values.componentName || !values.methodName) {
    viewSpEL.value = values.methodParams
      ? '${' + values.methodParams + '}'
      : '';
  } else {
    // 组件+方法+参数(多参，分割)
    const params = values.methodParams ? values.methodParams.split(',') : [];
    const methodParamsText = params.map((item: any) => `#${item}`).join(',');
    viewSpEL.value = `#{@${values.componentName}.${values.methodName}(${methodParamsText})}`;
  }
  values.viewSpel = viewSpEL.value;
}
</script>

<template>
  <BasicModal :title="title" width="800">
    <Form
      ref="formInstance"
      :model="formData"
      :label-col="FORM_LABEL_COL"
      @values-change="genSpel"
    >
      <FormItem
        :label="$t('pages.workflow.spel.componentName')"
        name="componentName"
      >
        <Input
          allow-clear
          class="w-full"
          v-model:value="formData.componentName"
        />
      </FormItem>
      <FormItem :label="$t('pages.workflow.spel.methodName')" name="methodName">
        <Input allow-clear class="w-full" v-model:value="formData.methodName" />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.spel.methodParams')"
        name="methodParams"
      >
        <Input
          allow-clear
          class="w-full"
          v-model:value="formData.methodParams"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.spel.expression')"
        name="viewSpel"
        :rules="formRules.viewSpel"
      >
        <Input disabled class="w-full" v-model:value="formData.viewSpel" />
      </FormItem>
      <FormItem :label="$t('pages.common.status')" name="status">
        <RadioGroup
          button-style="solid"
          option-type="button"
          :options="getDictOptions(DictEnum.SYS_NORMAL_DISABLE)"
          v-model:value="formData.status"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.spel.remark')"
        name="remark"
        class="items-start"
      >
        <Textarea
          :rows="4"
          allow-clear
          class="w-full"
          v-model:value="formData.remark"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
