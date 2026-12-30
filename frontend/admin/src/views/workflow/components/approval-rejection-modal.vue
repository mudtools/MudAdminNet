<!-- 审批驳回窗口：在线表单节点走 execute/handle 携带表单，业务表单节点走 backProcess -->
<script setup lang="ts">
import type { BackProcessReqData } from '@/api/workflow/task/model';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type { OnlineFormHandle } from './type';

import { ref } from 'vue';

import { executeHandle } from '@/api/workflow/designer';
import { backProcess, getBackTaskNode } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import {
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { FileUpload } from '@/components/upload';
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { getPopupContainer } from '@/utils';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem } from 'antdv-next';

import {
  completeApprovalWrite,
  createApprovalWriteMeta,
} from './approval-write';

const emit = defineEmits<{ complete: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

interface ModalProps {
  taskId: string;
  taskVersion?: null | number;
  nodeCode: string;
  onlineForm?: OnlineFormHandle;
}

interface FormData {
  attachment?: string;
  message?: string;
  nodeCode?: string;
  taskId: string;
}

function getDefaultValues(): FormData {
  return {
    attachment: '',
    message: '',
    nodeCode: undefined,
    taskId: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const nodeOptions = ref<{ label: string; value: string }[]>([]);
const onlineForm = ref<OnlineFormHandle>();
const taskVersion = ref<null | number>();
const submitting = ref(false);
const openError = ref('');
const uploadAccept = 'png, jpg, jpeg, doc, docx, xlsx, xls, ppt, pdf';

const formRules = ref<AntdFormRules<FormData>>({
  nodeCode: [
    {
      required: true,
      message: t('pages.workflow.components.approvalRejection.nodeRequired'),
    },
  ],
});

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    openError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.approvalRejection.nodesLoadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.approvalRejection.title'),
  fullscreenButton: false,
  class: 'min-h-[365px]',
  onConfirm: handleSubmit,
  async onOpenChange(isOpen) {
    handleReset();
    return openTask.run(isOpen, async (isCurrent) => {
      const {
        taskId,
        nodeCode,
        taskVersion: version,
        onlineForm: formHandle,
      } = modalApi.getData() as ModalProps;
      formData.value.taskId = taskId;
      taskVersion.value = version;
      onlineForm.value = formHandle;
      const resp = await getBackTaskNode(taskId, nodeCode);
      if (!isCurrent()) return;
      nodeOptions.value = resp.map((item) => ({
        label: item.nodeName,
        value: item.nodeCode,
      }));
      if (nodeOptions.value.length > 0) {
        formData.value.nodeCode = nodeOptions.value[0]?.value;
      }
    });
  },
});

async function handleSubmit() {
  if (submitting.value) {
    return;
  }
  if (openError.value) {
    window.message.warning(
      t('pages.workflow.components.approvalRejection.nodesLoadFailedRetry'),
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
    const data = formData.value;
    const meta = createApprovalWriteMeta(
      data.taskId,
      'reject',
      taskVersion.value,
    );
    if (onlineForm.value) {
      await onlineForm.value.waitForUploads?.();
      const valid = await onlineForm.value.validate();
      if (!valid) {
        window.message.warning(
          t('pages.workflow.components.common.onlineFormRequired'),
        );
        return;
      }
      await executeHandle(
        {
          taskId: data.taskId,
          skipType: 'REJECT',
          message: data.message,
          nodeCode: data.nodeCode,
        },
        {
          formData: onlineForm.value.getData(),
          fileId: data.attachment || undefined,
        },
        meta,
      );
    } else {
      const request: BackProcessReqData = {
        taskId: data.taskId,
        nodeCode: data.nodeCode,
        message: data.message,
        fileId: data.attachment || undefined,
      };
      await backProcess(request, meta);
    }
    completeApprovalWrite(data.taskId, 'reject');
    modalApi.close();
    emit('complete');
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.approvalRejection.submitFailed'),
    );
  } finally {
    submitting.value = false;
    modalApi.modalLoading(false);
  }
}

function handleReset() {
  formData.value = getDefaultValues();
  nodeOptions.value = [];
  onlineForm.value = undefined;
  taskVersion.value = undefined;
  openError.value = '';
  formInstance.value?.resetFields();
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
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem
        :label="$t('pages.workflow.components.approvalRejection.nodeLabel')"
        name="nodeCode"
        :rules="formRules.nodeCode"
      >
        <Select
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="nodeOptions"
          :placeholder="
            $t('pages.workflow.components.approvalRejection.nodePlaceholder')
          "
          v-model:value="formData.nodeCode"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.components.common.attachmentUpload')"
        name="attachment"
        class="items-start"
      >
        <FileUpload
          :accept="uploadAccept"
          :max-count="10"
          :max-size="20"
          v-model:value="formData.attachment"
        />
      </FormItem>
      <FormItem
        :label="$t('pages.workflow.components.common.approvalComment')"
        name="message"
        class="items-start"
      >
        <TextArea
          :rows="4"
          allow-clear
          class="w-full"
          v-model:value="formData.message"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
