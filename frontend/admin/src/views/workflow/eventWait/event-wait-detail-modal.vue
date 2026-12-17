<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Recordable } from '@/types';

import { ref } from 'vue';

import { eventWaitDetail } from '@/api/workflow/eventWait';
import { useVbenModal } from '@/components';
import { $t } from '@/locales';
import { renderDict } from '@/utils/render';
import { DictEnum, formatDateTime } from '@mud/foundation';
import { Descriptions, DescriptionsItem } from 'antdv-next';

const detail = ref<Recordable<any>>({});

const [BasicModal, modalApi] = useVbenModal({
  title: $t('pages.workflow.eventWait.detailTitle'),
  footer: false,
  fullscreenButton: false,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      detail.value = {};
      return null;
    }
    const { id } = modalApi.getData() as { id: ID };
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
      <DescriptionsItem :label="$t('pages.workflow.eventWait.recordId')">
        {{ detail.id }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.common.status')">
        <component
          :is="
            renderDict(detail.status ?? '', DictEnum.WF_EVENT_WAIT_STATUS, {
              fallback: detail.statusName ?? detail.status ?? '',
            })
          "
        />
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.eventType')">
        <component
          :is="
            renderDict(detail.eventType ?? '', DictEnum.WF_EVENT_TYPE, {
              fallback: detail.eventTypeName ?? detail.eventType ?? '',
            })
          "
        />
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.eventName')">
        {{ detail.eventName }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.flow')">
        {{ detail.flowName }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.nodeCode')">
        {{ detail.nodeCode }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.instanceId')">
        {{ detail.instanceId }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.businessId')">
        {{ detail.businessId }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.triggerPolicy')">
        {{ detail.triggerType }} / {{ detail.triggerInterval }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.nextTrigger')">
        {{ formatDateTime(detail.nextTriggerAt) || '-' }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.retryCount')">
        {{ detail.retryCount ?? 0 }}/{{ detail.maxRetryCount ?? 0 }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.repeatCount')">
        {{ detail.repeatCount ?? 0 }}/{{ detail.maxRepeatCount ?? 0 }}
      </DescriptionsItem>
      <DescriptionsItem
        :span="2"
        :label="$t('pages.workflow.eventWait.payload')"
      >
        <pre class="break-all whitespace-pre-wrap">{{ detail.payload }}</pre>
      </DescriptionsItem>
      <DescriptionsItem
        :span="2"
        :label="$t('pages.workflow.eventWait.lastError')"
      >
        <pre class="break-all whitespace-pre-wrap">{{ detail.lastError }}</pre>
      </DescriptionsItem>
    </Descriptions>
  </BasicModal>
</template>
