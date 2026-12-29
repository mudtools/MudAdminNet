<!-- 弹窗查看流程信息 -->
<script setup lang="ts">
import type { FlowInstanceInfo } from '@/api/workflow/instance/model';

import { ref } from 'vue';

import { getTaskByBusinessId } from '@/api/workflow/instance';
import { useVbenModal } from '@/components';
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { useI18n } from '@mud/ui/locales';
import { Alert, Spin } from 'antdv-next';

import ApprovalPanel from './approval-panel.vue';

interface ModalProps {
  businessId: string;
}

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const taskInfo = ref<FlowInstanceInfo>();
const loadError = ref('');

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    loadError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.flowInfo.loadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.flowInfo.title'),
  width: 1000,
  footer: false,
  onClosed: () => {
    taskInfo.value = undefined;
    loadError.value = '';
  },
  onOpenChange(isOpen) {
    if (!isOpen) {
      taskInfo.value = undefined;
      loadError.value = '';
    }
    return openTask.run(isOpen, async (isCurrent) => {
      const { businessId } = modalApi.getData() as ModalProps;
      const taskResp = await getTaskByBusinessId(businessId);
      if (!isCurrent()) return;
      taskInfo.value = taskResp;
    });
  },
});
</script>

<template>
  <BasicModal>
    <Alert
      v-if="loadError"
      class="mb-4"
      type="error"
      show-icon
      :message="loadError"
    />
    <ApprovalPanel :task="taskInfo" type="readonly">
      <template #empty>
        <Spin
          class="flex h-[200px] w-full items-center justify-center"
          size="large"
        />
      </template>
    </ApprovalPanel>
  </BasicModal>
</template>
