<!-- 流程发起(启动)的弹窗 -->
<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type { CompleteTaskReqData } from '@/api/workflow/task/model';
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { completeTask, getTaskByTaskId } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import { FileUpload } from '@/components/upload';
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem } from 'antdv-next';
import { cloneDeep } from 'lodash-es';

import {
  completeApprovalWrite,
  createApprovalWriteMeta,
} from './approval-write';
import CopyComponent from './copy-component.vue';

interface Emits {
  complete: [];
  cancel: [];
}

const emit = defineEmits<Emits>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

interface ModalProps {
  taskId: string;
  /** 本次办理补充的流程变量，与节点默认变量 varList 合并后提交 */
  variables?: Record<string, any>;
}

interface FormData {
  attachment?: string;
  flowCopyList: User[];
}

function getDefaultValues(): FormData {
  return {
    attachment: '',
    flowCopyList: [],
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const copyPermission = ref(false);
const defaultVariables = ref<Record<string, string>>({});
const taskVersion = ref<null | number>();
const submitting = ref(false);
const openError = ref('');

// 引擎当前只投递站内信（messageType 固定含 "1"）；邮件/短信属后续通道能力，
// 未接入前不展示选项，避免"选了没效果"。
const uploadAccept = 'png, jpg, jpeg, doc, docx, xlsx, xls, ppt, pdf';

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    openError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.applyModal.openLoadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.applyModal.title'),
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onCancel: () => {
    emit('cancel');
    modalApi.close();
    handleReset();
  },
  async onOpenChange(isOpen) {
    handleReset();
    return openTask.run(isOpen, async (isCurrent) => {
      const { taskId } = modalApi.getData() as ModalProps;
      const resp = await getTaskByTaskId(taskId);
      if (!isCurrent()) return;
      const buttonPermissions = Object.fromEntries(
        (resp.buttonList ?? []).map((code) => [code, true]),
      );
      copyPermission.value = buttonPermissions.copy === true;
      defaultVariables.value = { ...(resp.varList ?? {}) };
      taskVersion.value = resp.taskVersion ?? undefined;
    });
  },
});

async function handleSubmit() {
  if (submitting.value) {
    return;
  }
  if (openError.value) {
    window.message.warning(
      t('pages.workflow.components.applyModal.openLoadFailedRetry'),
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
    const { flowCopyList, attachment } = cloneDeep(formData.value);
    const { taskId, variables } = modalApi.getData() as ModalProps;
    const requestData: CompleteTaskReqData = {
      taskId,
      skipType: 'PASS',
      fileId: attachment || undefined,
      messageType: ['1'],
      flowCopyList: flowCopyList.map((item) => ({
        userId: item.userId,
        userName: item.nickName,
      })),
      variables: { ...defaultVariables.value, ...variables },
    };
    const meta = createApprovalWriteMeta(taskId, 'approve', taskVersion.value);
    await completeTask(requestData, meta);
    completeApprovalWrite(taskId, 'approve');
    modalApi.close();
    emit('complete');
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.applyModal.submitFailed'),
    );
  } finally {
    submitting.value = false;
    modalApi.modalLoading(false);
  }
}

function handleReset() {
  formData.value = getDefaultValues();
  copyPermission.value = false;
  defaultVariables.value = {};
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
        v-if="copyPermission"
        :label="$t('pages.workflow.components.common.copyTo')"
        name="flowCopyList"
      >
        <CopyComponent v-model:user-list="formData.flowCopyList" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
