<!-- 复活流程：仅已结束实例可用，按目标审批节点重建待办 -->
<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { getReviveNode, reviveInstance } from '@/api/workflow/instance';
import { useVbenModal } from '@/components';
import {
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem } from 'antdv-next';
import { cloneDeep } from 'lodash-es';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

interface FormData {
  instanceId?: ID;
  message?: string;
  nodeCode?: string;
}

function getDefaultValues(): FormData {
  return { instanceId: undefined, message: '', nodeCode: undefined };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const nodeOptions = ref<{ label: string; value: string }[]>([]);

const formRules = ref<AntdFormRules<FormData>>({});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.processInstance.revive'),
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onCancel: handleCancel,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      const { id } = modalApi.getData() as { id: ID };
      formData.value.instanceId = id;
      const nodes = await getReviveNode(id);
      nodeOptions.value = nodes.map((node) => ({
        label: node.nodeName ?? node.nodeCode,
        value: node.nodeCode,
      }));
    } finally {
      modalApi.modalLoading(false);
    }
    return null;
  },
});

async function handleCancel() {
  modalApi.close();
  formData.value = getDefaultValues();
  nodeOptions.value = [];
  formInstance.value?.resetFields();
}

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    await reviveInstance(data as any);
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
    <Form layout="vertical" ref="formInstance" :model="formData">
      <FormItem
        :label="$t('pages.workflow.processInstance.reviveNodeLabel')"
        name="nodeCode"
        :rules="formRules.nodeCode"
      >
        <Select
          allow-clear
          class="w-full"
          :options="nodeOptions"
          v-model:value="formData.nodeCode"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.processInstance.reviveReason')"
        name="message"
      >
        <TextArea class="w-full" v-model:value="formData.message" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
