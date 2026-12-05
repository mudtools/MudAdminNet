<!-- 强制跳转：管理员作废当前待办，流程落到指定审批节点重新生成待办 -->
<script setup lang="ts">
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { getJumpTaskNode, jumpTask } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import {
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { useI18n } from '@mud/ui/locales';
import { Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ complete: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

interface FormData {
  message?: string;
  nodeCode?: string;
}

function getDefaultValues(): FormData {
  return { message: '', nodeCode: undefined };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const nodeOptions = ref<{ label: string; value: string }[]>([]);
const taskId = ref('');

const formRules = ref<AntdFormRules<FormData>>({
  nodeCode: [
    {
      required: true,
      message: t('pages.workflow.components.flowJump.nodeRequired'),
    },
  ],
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.flowJump.title'),
  fullscreenButton: false,
  onConfirm: handleSubmit,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      formData.value = getDefaultValues();
      nodeOptions.value = [];
      formInstance.value?.resetFields();
      return null;
    }
    modalApi.modalLoading(true);
    try {
      taskId.value = (modalApi.getData() as { taskId: string }).taskId;
      const nodes = await getJumpTaskNode(taskId.value);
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

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    await formInstance.value?.validate();
    await jumpTask({
      message: formData.value.message,
      nodeCode: formData.value.nodeCode!,
      taskId: taskId.value,
    });
    emit('complete');
    modalApi.close();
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
        :label="$t('pages.workflow.components.flowJump.targetNode')"
        name="nodeCode"
        :rules="formRules.nodeCode"
      >
        <Select
          class="w-full"
          :options="nodeOptions"
          v-model:value="formData.nodeCode"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.components.flowJump.reason')"
        name="message"
      >
        <TextArea class="w-full" v-model:value="formData.message" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
