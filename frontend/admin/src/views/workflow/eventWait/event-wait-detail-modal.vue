<script setup lang="ts">
import type { ID } from '@/api/common';
import type { Recordable } from '@/types';

import { computed, ref } from 'vue';

import { eventWaitDetail } from '@/api/workflow/eventWait';
import { useVbenModal } from '@/components';
import { $t } from '@/locales';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions, DescriptionsItem } from 'antdv-next';

import { STATUS_META } from './data';

const { locale, t } = useI18n() as unknown as {
  locale: { value: string };
  t: (key: string) => string;
};

const detail = ref<Recordable<any>>({});

const statusText = computed(() => {
  // 读取 locale 建立响应式依赖：切换语言后状态标签同步更新
  void locale.value;
  const meta = STATUS_META[detail.value.status as string];
  return meta ? t(meta.text) : detail.value.status;
});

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
        {{ statusText }}
      </DescriptionsItem>
      <DescriptionsItem :label="$t('pages.workflow.eventWait.eventType')">
        {{ detail.eventTypeName ?? detail.eventType }}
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
