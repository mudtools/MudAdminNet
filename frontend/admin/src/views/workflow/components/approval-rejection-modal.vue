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
import { $t } from '@/locales';
import { getPopupContainer } from '@/utils';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Alert, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ complete: [] }>();

interface ModalProps {
  taskId: string;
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
const openError = ref('');
const uploadAccept = 'png, jpg, jpeg, doc, docx, xlsx, xls, ppt, pdf';

const formRules = ref<AntdFormRules<FormData>>({
  nodeCode: [{ required: true, message: $t('ui.formRules.selectRequired') }],
});

const [BasicModal, modalApi] = useVbenModal({
  title: '审批驳回',
  fullscreenButton: false,
  class: 'min-h-[365px]',
  onConfirm: handleSubmit,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      handleReset();
      return null;
    }
    handleReset();
    modalApi.modalLoading(true);
    try {
      const {
        taskId,
        nodeCode,
        onlineForm: formHandle,
      } = modalApi.getData() as ModalProps;
      formData.value.taskId = taskId;
      onlineForm.value = formHandle;
      const resp = await getBackTaskNode(taskId, nodeCode);
      nodeOptions.value = resp.map((item) => ({
        label: item.nodeName,
        value: item.nodeCode,
      }));
      if (nodeOptions.value.length > 0) {
        formData.value.nodeCode = nodeOptions.value[0]?.value;
      }
    } catch (error) {
      openError.value =
        error instanceof Error ? error.message : '可驳回节点加载失败';
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function handleSubmit() {
  if (openError.value) {
    window.message.warning('可驳回节点加载失败，请重新打开后再驳回');
    return;
  }
  try {
    modalApi.modalLoading(true);
    await formInstance.value?.validate();
    const data = formData.value;
    if (onlineForm.value) {
      await onlineForm.value.waitForUploads?.();
      const valid = await onlineForm.value.validate();
      if (!valid) {
        window.message.warning('请完善在线表单必填项');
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
      );
    } else {
      const request: BackProcessReqData = {
        taskId: data.taskId,
        nodeCode: data.nodeCode,
        message: data.message,
        fileId: data.attachment || undefined,
      };
      await backProcess(request);
    }
    modalApi.close();
    emit('complete');
  } catch (error) {
    window.message.error(
      error instanceof Error ? error.message : '驳回提交失败，请稍后重试',
    );
  } finally {
    modalApi.modalLoading(false);
  }
}

function handleReset() {
  formData.value = getDefaultValues();
  nodeOptions.value = [];
  onlineForm.value = undefined;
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
      <FormItem label="驳回节点" name="nodeCode" :rules="formRules.nodeCode">
        <Select
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="nodeOptions"
          placeholder="选择要退回的节点"
          v-model:value="formData.nodeCode"
        />
      </FormItem>
      <FormItem label="附件上传" name="attachment" class="items-start">
        <FileUpload
          :accept="uploadAccept"
          :max-count="10"
          :max-size="20"
          v-model:value="formData.attachment"
        />
      </FormItem>
      <FormItem label="审批意见" name="message" class="items-start">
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
