<!-- 审批同意的弹窗 -->
<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type {
  CompleteTaskReqData,
  NextNodeInfo,
} from '@/api/workflow/task/model';
import type { FormInstance } from 'antdv-next';

import type { OnlineFormHandle } from './type';

import { ref } from 'vue';

import { executeHandle } from '@/api/workflow/designer';
import { completeTask, getNextNodeList } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import { FormTextArea as TextArea } from '@/components/global/form';
import { FileUpload } from '@/components/upload';
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { cloneDeep } from '@/utils';
import { FORM_LABEL_COL } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form, FormItem } from 'antdv-next';

import {
  completeApprovalWrite,
  createApprovalWriteMeta,
} from './approval-write';
import CopyComponent from './copy-component.vue';

const emit = defineEmits<{ complete: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

interface ModalProps {
  taskId: string;
  taskVersion?: null | number;
  copyPermission: boolean;
  assignPermission: boolean;
  onlineForm?: OnlineFormHandle;
}

interface FormData {
  assigneeMap?: Record<string, string>;
  attachment?: string;
  flowCopyList: User[];
  message?: string;
  taskId: string;
}

function getDefaultValues(): FormData {
  return {
    assigneeMap: undefined,
    attachment: '',
    flowCopyList: [],
    message: '',
    taskId: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const copyPermission = ref(false);
const assignPermission = ref(false);
const onlineForm = ref<OnlineFormHandle>();
const taskVersion = ref<null | number>();
const submitting = ref(false);
const openError = ref('');
const uploadAccept = 'png, jpg, jpeg, doc, docx, xlsx, xls, ppt, pdf';
const nextNodeInfo = ref<(NextNodeInfo & { selectUserList: User[] })[]>([]);

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    openError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.approvalModal.nextNodeLoadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.approvalModal.title'),
  fullscreenButton: false,
  class: 'min-h-[365px]',
  onConfirm: handleSubmit,
  async onOpenChange(isOpen) {
    handleReset();
    return openTask.run(isOpen, async (isCurrent) => {
      const data = modalApi.getData() as ModalProps;
      const { taskId } = data;
      copyPermission.value = data.copyPermission;
      assignPermission.value = data.assignPermission;
      onlineForm.value = data.onlineForm;
      taskVersion.value = data.taskVersion;
      formData.value.taskId = taskId;

      if (assignPermission.value) {
        const resp = await getNextNodeList({ taskId });
        if (!isCurrent()) return;
        nextNodeInfo.value = resp.map((item) => ({
          ...item,
          selectUserList: [],
        }));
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
      t('pages.workflow.components.approvalModal.nextNodeLoadFailedRetry'),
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
    const data = cloneDeep(formData.value);
    const flowCopyList = data.flowCopyList.map((item) => ({
      userId: item.userId,
      userName: item.nickName,
    }));
    const requestData: CompleteTaskReqData = {
      taskId: data.taskId,
      skipType: 'PASS',
      message: data.message,
      fileId: data.attachment || undefined,
      flowCopyList,
      messageType: ['1'],
      notice: data.message,
    };

    if (assignPermission.value) {
      for (const item of nextNodeInfo.value) {
        if (!item.nodeCode || item.selectUserList.length === 0) {
          window.message.warning(
            t('pages.workflow.components.approvalModal.assigneeRequired', {
              node: item.nodeName,
            }),
          );
          return;
        }
      }
      requestData.assigneeMap = Object.fromEntries(
        nextNodeInfo.value.map((item) => [
          item.nodeCode!,
          item.selectUserList.map((user) => user.userId).join(','),
        ]),
      );
    }

    const meta = createApprovalWriteMeta(
      data.taskId,
      'approve',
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
          skipType: 'PASS',
          message: data.message,
        },
        {
          formData: onlineForm.value.getData(),
          fileId: data.attachment || undefined,
          flowCopyList,
          assigneeMap: requestData.assigneeMap,
          messageType: ['1'],
          notice: data.message,
        },
        meta,
      );
    } else {
      await completeTask(requestData, meta);
    }
    completeApprovalWrite(data.taskId, 'approve');
    modalApi.close();
    emit('complete');
  } catch (error) {
    window.message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.approvalModal.submitFailed'),
    );
  } finally {
    submitting.value = false;
    modalApi.modalLoading(false);
  }
}

function handleReset() {
  formData.value = getDefaultValues();
  copyPermission.value = false;
  assignPermission.value = false;
  onlineForm.value = undefined;
  taskVersion.value = undefined;
  openError.value = '';
  nextNodeInfo.value = [];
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
      <FormItem
        v-if="assignPermission"
        :label="$t('pages.workflow.components.approvalModal.nextApprovers')"
        name="assigneeMap"
      >
        <div class="flex flex-col gap-2">
          <div
            v-for="item in nextNodeInfo"
            :key="item.nodeCode ?? item.nodeName ?? ''"
            class="flex items-center gap-2"
          >
            <template v-if="item.permissionFlag">
              <span class="opacity-70">{{ item.nodeName }}</span>
              <CopyComponent
                :allow-user-ids="item.permissionFlag"
                v-model:user-list="item.selectUserList"
              />
            </template>
            <span v-else class="text-red-500">
              {{ $t('pages.workflow.components.approvalModal.noPermission') }}
            </span>
          </div>
        </div>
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
