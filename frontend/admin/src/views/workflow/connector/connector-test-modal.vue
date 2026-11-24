<script setup lang="ts">
import type { FlowConnectorTestResult } from '@/api/workflow/connector/model';

import { ref } from 'vue';

import { flowConnectorTest } from '@/api/workflow/connector';
import { useVbenModal } from '@/components';
import { Button, Input, TextArea } from 'antdv-next';

const connectorId = ref<null | string>(null);
const connectorName = ref('');
const path = ref('');
const body = ref('');
const running = ref(false);
const result = ref<FlowConnectorTestResult | null>(null);

const [BasicModal, modalApi] = useVbenModal({
  footer: false,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData() as { id: string; name?: string };
    connectorId.value = data.id;
    connectorName.value = data.name ?? '';
    path.value = '';
    body.value = '';
    result.value = null;
  },
});

async function run() {
  if (!connectorId.value) {
    return;
  }
  running.value = true;
  result.value = null;
  try {
    result.value = await flowConnectorTest(connectorId.value, {
      body: body.value || undefined,
      path: path.value || undefined,
    });
  } finally {
    running.value = false;
  }
}
</script>

<template>
  <BasicModal :title="`连接器测试 - ${connectorName}`" width="760">
    <div class="flex flex-col gap-3">
      <div class="flex items-center gap-2">
        <span class="w-20 text-right text-sm">相对路径</span>
        <Input
          allow-clear
          class="flex-1"
          placeholder="留空直接调用基础地址，如 /api/hooks/leave"
          v-model:value="path"
        />
      </div>
      <div class="flex items-start gap-2">
        <span class="w-20 pt-1 text-right text-sm">请求体</span>
        <TextArea
          :rows="5"
          class="flex-1"
          placeholder='GET 忽略；JSON 示例：{"orderNo":"A001"}'
          v-model:value="body"
        />
      </div>
      <div>
        <Button type="primary" :loading="running" @click="run">运行测试</Button>
      </div>
      <div v-if="result" class="rounded-md border p-3 text-sm">
        <div class="mb-2 font-medium">
          <span :class="result.success ? 'text-green-600' : 'text-red-600'">
            {{ result.success ? '调用成功' : '调用失败' }}
          </span>
          <span v-if="result.statusCode" class="ml-2"
            >HTTP {{ result.statusCode }}</span
          >
        </div>
        <div v-if="result.message" class="break-all text-red-600">
          {{ result.message }}
        </div>
        <pre
          v-if="result.body"
          class="max-h-60 overflow-auto break-all whitespace-pre-wrap"
          >{{ result.body }}</pre>
      </div>
    </div>
  </BasicModal>
</template>
