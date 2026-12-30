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
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem } from 'antdv-next';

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
const openError = ref('');
const submitting = ref(false);

const formRules = ref<AntdFormRules<FormData>>({
  nodeCode: [
    {
      required: true,
      message: t('pages.workflow.components.flowJump.nodeRequired'),
    },
  ],
});

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    openError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.flowJump.loadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.flowJump.title'),
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onOpenChange(isOpen) {
    openError.value = '';
    if (!isOpen) {
      formData.value = getDefaultValues();
      nodeOptions.value = [];
      taskId.value = '';
      formInstance.value?.resetFields();
    }
    return openTask.run(isOpen, async (isCurrent) => {
      taskId.value = (modalApi.getData() as { taskId: string }).taskId;
      const nodes = await getJumpTaskNode(taskId.value);
      if (!isCurrent()) return;
      nodeOptions.value = nodes.map((node) => ({
        label: node.nodeName ?? node.nodeCode,
        value: node.nodeCode,
      }));
    });
  },
});

async function handleSubmit() {
  if (submitting.value) return;
  if (openError.value) {
    window.message.warning(
      t('pages.workflow.components.flowJump.loadFailedRetry'),
    );
    return;
  }
  submitting.value = true;
  try {
    modalApi.modalLoading(true);
    try {
      await formInstance.value?.validate();
    } catch {
      return;
    }
    const nodeCode = formData.value.nodeCode;
    if (!nodeCode) return;
    await jumpTask({
      message: formData.value.message,
      nodeCode,
      taskId: taskId.value,
    });
    emit('complete');
    modalApi.close();
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.flowJump.submitFailed'),
    );
  } finally {
    submitting.value = false;
    modalApi.modalLoading(false);
  }
}
</script>

<template>
  <BasicModal>
    <Alert
      v-if="openError"
      class="mb-4"
      type="error"
      show-icon
      :message="openError"
    />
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
