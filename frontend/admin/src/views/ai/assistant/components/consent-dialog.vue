<script setup lang="ts">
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
    title="发送附件前请确认"
    @cancel="emit('cancel')"
    @ok="emit('confirm')"
  >
    <div class="text-sm leading-6">
      <p>你选择的附件内容会随本轮提问发送给第三方模型服务商，用于生成回答。</p>
      <p>请勿上传包含密钥、身份证号、客户隐私等敏感信息的文件。</p>
      <p>确认后系统会记录本次同意；你可以随时在对话页撤回。</p>
    </div>
  </Modal>
</template>
