<!-- 弹窗查看流程信息 -->
<script setup lang="ts">
import type { FlowInstanceInfo } from '@/api/workflow/instance/model';

import { ref } from 'vue';

import { getTaskByBusinessId } from '@/api/workflow/instance';
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';
import { Spin } from 'antdv-next';

import { ApprovalPanel } from '.';

interface ModalProps {
  businessId: string;
}

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const taskInfo = ref<FlowInstanceInfo>();

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.flowInfo.title'),
  width: 1000,
  footer: false,
  onClosed: () => {
    taskInfo.value = undefined;
  },
  onOpenChange: async (isOpen) => {
    if (!isOpen) {
      return null;
    }
    const { businessId } = modalApi.getData() as ModalProps;
    const taskResp = await getTaskByBusinessId(businessId);
    taskInfo.value = taskResp;
  },
});
</script>

<template>
  <BasicModal>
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
