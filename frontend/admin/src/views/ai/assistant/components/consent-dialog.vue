<script setup lang="ts">
import { WarningOutlined } from '@antdv-next/icons';
import { Modal } from 'antdv-next';

defineProps<{ loading?: boolean; open: boolean }>();
const emit = defineEmits<{ cancel: []; confirm: [] }>();
</script>

<template>
  <Modal
    :confirm-loading="loading"
    :open="open"
    cancel-text="取消"
    ok-text="同意并继续"
    @cancel="emit('cancel')"
    @ok="emit('confirm')"
  >
    <template #title>
      <span class="flex items-center gap-2">
        <WarningOutlined class="text-orange-500" />
        发送附件前请确认
      </span>
    </template>
    <div class="text-sm leading-6">
      <p>你选择的附件内容会随本轮提问发送给第三方模型服务商，用于生成回答。</p>
      <p>请勿上传包含密钥、身份证号、客户隐私等敏感信息的文件。</p>
      <p>确认后系统会记录本次同意；你可以随时在对话页撤回。</p>
    </div>
  </Modal>
</template>
