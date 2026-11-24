<script setup lang="ts">
import { ref } from 'vue';

import { sensitiveTermPreview } from '@/api/system/sensitive-term';
import { useVbenModal } from '@/components';
import { TextArea } from 'antdv-next';

const source = ref('');
const result = ref('');
const running = ref(false);

async function handlePreview() {
  running.value = true;
  try {
    result.value = await sensitiveTermPreview(source.value);
  } finally {
    running.value = false;
  }
}

const [BasicModal, modalApi] = useVbenModal({
  width: 680,
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { text } = modalApi.getData() as { text?: string };
    source.value = text ?? '';
    result.value = '';
    if (source.value) {
      void handlePreview();
    }
  },
  onClosed() {
    source.value = '';
    result.value = '';
  },
});
</script>

<template>
  <BasicModal title="脱敏效果预览">
    <div class="flex flex-col gap-3">
      <div class="text-xs text-gray-400">
        仅演示当前生效规则（忽略豁免角色/权限，模拟普通用户）；停用或时间窗外的规则不参与预览。
      </div>
      <TextArea
        :rows="5"
        :maxlength="2000"
        show-count
        allow-clear
        placeholder="输入包含敏感词的文本，例如：通信工程一期"
        v-model:value="source"
      />
      <div class="flex justify-end">
        <a-button type="primary" :loading="running" @click="handlePreview">
          预览
        </a-button>
      </div>
      <div class="rounded-md border border-gray-200 p-3">
        <div class="mb-1 text-xs text-gray-400">脱敏后（普通用户视图）</div>
        <div class="min-h-10 break-all whitespace-pre-wrap">
          {{ result || '—' }}
        </div>
      </div>
    </div>
  </BasicModal>
</template>
