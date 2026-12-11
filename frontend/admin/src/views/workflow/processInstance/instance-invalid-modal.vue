<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { workflowInstanceInvalid } from '@/api/workflow/instance';
import { useVbenModal } from '@/components';
import { FormTextArea as Textarea } from '@/components/global/form';
import { $t } from '@/locales';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem } from 'antdv-next';
import { cloneDeep } from 'lodash-es';

const emit = defineEmits<{ reload: [] }>();

interface FormData {
  comment?: string;
  id?: ID;
}

function getDefaultValues(): FormData {
  return {
    comment: '',
    id: undefined,
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formRules = ref<AntdFormRules<FormData>>({
  comment: [{ required: true, message: $t('ui.formRules.required') }],
});

const [BasicModal, modalApi] = useVbenModal({
  onConfirm: handleSubmit,
  onCancel: handleCancel,
  fullscreenButton: false,
  title: $t('pages.workflow.processInstance.invalidReason'),
});

async function handleCancel() {
  modalApi.close();
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
}

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    data.id = modalApi.getData().id;
    await workflowInstanceInvalid(data as any);
    emit('reload');
    handleCancel();
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.modalLoading(false);
  }
}
</script>

<template>
  <BasicModal>
    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <FormItem
        :label="$t('pages.workflow.processInstance.invalidReason')"
        name="comment"
        :rules="formRules.comment"
      >
        <Textarea :rows="4" class="w-full" v-model:value="formData.comment" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
