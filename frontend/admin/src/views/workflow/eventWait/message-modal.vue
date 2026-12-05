<!-- 消息投递：事件名必填；实例/业务二选一，都留空时按消息启动订阅处理 -->
<script setup lang="ts">
import { computed, ref } from 'vue';

import { eventMessageDeliver } from '@/api/workflow/eventWait';
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';
import { Input, message, RadioGroup, TextArea } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

type Target = 'business' | 'instance' | 'start';

const targetOptions = computed(() => [
  { label: t('pages.workflow.eventWait.targetInstance'), value: 'instance' },
  { label: t('pages.workflow.eventWait.targetBusiness'), value: 'business' },
  { label: t('pages.workflow.eventWait.targetStart'), value: 'start' },
]);

const eventName = ref('');
const target = ref<Target>('instance');
const instanceId = ref('');
const businessId = ref('');
const payload = ref('');

const [BasicModal, modalApi] = useVbenModal({
  onCancel: close,
  onConfirm: handleSubmit,
  onOpenChange(isOpen) {
    if (!isOpen) {
      reset();
      return;
    }
    const data = modalApi.getData() as undefined | { eventName?: string };
    eventName.value = data?.eventName ?? '';
  },
  title: t('pages.workflow.eventWait.deliverMessage'),
  width: 520,
});

function reset() {
  eventName.value = '';
  target.value = 'instance';
  instanceId.value = '';
  businessId.value = '';
  payload.value = '';
}

function close() {
  modalApi.close();
}

function validatePayload(): boolean {
  const text = payload.value.trim();
  if (!text) {
    return true;
  }
  try {
    const parsed = JSON.parse(text);
    if (
      parsed === null ||
      typeof parsed !== 'object' ||
      Array.isArray(parsed)
    ) {
      message.warning(t('pages.workflow.eventWait.payloadMustObject'));
      return false;
    }
    return true;
  } catch {
    message.warning(t('pages.workflow.eventWait.payloadInvalidJson'));
    return false;
  }
}

async function handleSubmit() {
  if (!eventName.value.trim()) {
    message.warning(t('pages.workflow.eventWait.eventNameRequired'));
    return;
  }
  if (target.value === 'instance' && !instanceId.value.trim()) {
    message.warning(t('pages.workflow.eventWait.instanceRequired'));
    return;
  }
  if (target.value === 'business' && !businessId.value.trim()) {
    message.warning(t('pages.workflow.eventWait.businessRequired'));
    return;
  }
  if (!validatePayload()) {
    return;
  }

  try {
    modalApi.modalLoading(true);
    const count = await eventMessageDeliver(eventName.value.trim(), {
      businessId:
        target.value === 'business' ? businessId.value.trim() : undefined,
      instanceId:
        target.value === 'instance' ? instanceId.value.trim() : undefined,
      payload: payload.value.trim() || undefined,
    });
    message.success(t('pages.workflow.eventWait.delivered', { count }));
    emit('reload');
    close();
  } finally {
    modalApi.modalLoading(false);
  }
}
</script>

<template>
  <BasicModal>
    <div class="flex flex-col gap-3">
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.eventWait.eventName') }}
        </span>
        <Input
          v-model:value="eventName"
          :placeholder="$t('pages.workflow.eventWait.eventNamePlaceholder')"
        />
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.eventWait.target') }}
        </span>
        <RadioGroup v-model:value="target" :options="targetOptions" />
        <Input
          v-if="target === 'instance'"
          v-model:value="instanceId"
          :placeholder="$t('pages.workflow.eventWait.instanceIdPlaceholder')"
        />
        <Input
          v-else-if="target === 'business'"
          v-model:value="businessId"
          :placeholder="$t('pages.workflow.eventWait.businessIdPlaceholder')"
        />
        <span v-else class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.eventWait.startHint') }}
        </span>
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.eventWait.payloadLabel') }}
        </span>
        <TextArea
          v-model:value="payload"
          :auto-size="{ minRows: 3, maxRows: 8 }"
          :placeholder="$t('pages.workflow.eventWait.payloadPlaceholder')"
        />
      </div>
    </div>
  </BasicModal>
</template>
