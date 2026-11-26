<!-- 消息投递：事件名必填；实例/业务二选一，都留空时按消息启动订阅处理 -->
<script setup lang="ts">
import { ref } from 'vue';

import { eventMessageDeliver } from '@/api/workflow/eventWait';
import { useVbenModal } from '@/components';
import { Input, message, RadioGroup, TextArea } from 'antdv-next';

const emit = defineEmits<{ reload: [] }>();

type Target = 'business' | 'instance' | 'start';

const targetOptions = [
  { label: '指定实例', value: 'instance' },
  { label: '按业务 ID', value: 'business' },
  { label: '消息启动', value: 'start' },
];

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
  title: '投递消息',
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
      message.warning('载荷必须是 JSON 对象');
      return false;
    }
    return true;
  } catch {
    message.warning('载荷不是合法的 JSON');
    return false;
  }
}

async function handleSubmit() {
  if (!eventName.value.trim()) {
    message.warning('请输入事件名称');
    return;
  }
  if (target.value === 'instance' && !instanceId.value.trim()) {
    message.warning('请输入流程实例 ID');
    return;
  }
  if (target.value === 'business' && !businessId.value.trim()) {
    message.warning('请输入业务 ID');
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
    message.success(`已触发 ${count} 条`);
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
        <span class="text-muted-foreground text-xs">事件名称</span>
        <Input v-model:value="eventName" placeholder="如 leave.submitted" />
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs">投递目标</span>
        <RadioGroup v-model:value="target" :options="targetOptions" />
        <Input
          v-if="target === 'instance'"
          v-model:value="instanceId"
          placeholder="流程实例 ID"
        />
        <Input
          v-else-if="target === 'business'"
          v-model:value="businessId"
          placeholder="业务 ID，如 leave:12"
        />
        <span v-else class="text-muted-foreground text-xs">
          不指定实例/业务，按事件名匹配消息启动订阅并新建实例。
        </span>
      </div>
      <div class="flex flex-col gap-1">
        <span class="text-muted-foreground text-xs"
          >载荷（JSON 对象，可空）</span
        >
        <TextArea
          v-model:value="payload"
          :auto-size="{ minRows: 3, maxRows: 8 }"
          placeholder='如 {"reason":"补件"}'
        />
      </div>
    </div>
  </BasicModal>
</template>
