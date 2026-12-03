<script setup lang="ts">
import type { Recordable } from '@/types';

import { ref } from 'vue';

import { eventWaitDetail } from '@/api/workflow/eventWait';
import { useVbenModal } from '@/components';
import { formatDateTime } from '@mud/foundation';
import { Descriptions, DescriptionsItem } from 'antdv-next';

import { STATUS_META } from './data';

const detail = ref<Recordable<any>>({});

const [BasicModal, modalApi] = useVbenModal({
  title: '事件等待详情',
  footer: false,
  fullscreenButton: false,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      detail.value = {};
      return null;
    }
    const { id } = modalApi.getData() as { id: number | string };
    modalApi.modalLoading(true);
    try {
      detail.value = await eventWaitDetail(id);
    } finally {
      modalApi.modalLoading(false);
    }
  },
});
</script>

<template>
  <BasicModal :width="720">
    <Descriptions :column="2" bordered size="small">
      <DescriptionsItem label="记录ID">{{ detail.id }}</DescriptionsItem>
      <DescriptionsItem label="状态">
        {{ STATUS_META[detail.status as string]?.text ?? detail.status }}
      </DescriptionsItem>
      <DescriptionsItem label="事件类型">
        {{ detail.eventTypeName ?? detail.eventType }}
      </DescriptionsItem>
      <DescriptionsItem label="事件名称">{{
        detail.eventName
      }}</DescriptionsItem>
      <DescriptionsItem label="流程">{{ detail.flowName }}</DescriptionsItem>
      <DescriptionsItem label="事件节点">{{
        detail.nodeCode
      }}</DescriptionsItem>
      <DescriptionsItem label="关联实例">{{
        detail.instanceId
      }}</DescriptionsItem>
      <DescriptionsItem label="业务主键">{{
        detail.businessId
      }}</DescriptionsItem>
      <DescriptionsItem label="触发策略">
        {{ detail.triggerType }} / {{ detail.triggerInterval }}
      </DescriptionsItem>
      <DescriptionsItem label="下次触发">{{
        formatDateTime(detail.nextTriggerAt) || '-'
      }}</DescriptionsItem>
      <DescriptionsItem label="重试次数">
        {{ detail.retryCount ?? 0 }}/{{ detail.maxRetryCount ?? 0 }}
      </DescriptionsItem>
      <DescriptionsItem label="触发次数">
        {{ detail.repeatCount ?? 0 }}/{{ detail.maxRepeatCount ?? 0 }}
      </DescriptionsItem>
      <DescriptionsItem :span="2" label="载荷">
        <pre class="break-all whitespace-pre-wrap">{{ detail.payload }}</pre>
      </DescriptionsItem>
      <DescriptionsItem :span="2" label="最后错误">
        <pre class="break-all whitespace-pre-wrap">{{
          detail.lastError
        }}</pre>
      </DescriptionsItem>
    </Descriptions>
  </BasicModal>
</template>
