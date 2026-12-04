<script setup lang="ts">
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { computed, ref } from 'vue';

import { documentApi } from '@/api/document';
import { buildShareUrl } from '@mud/documents/share';
import { CopyOutlined } from '@antdv-next/icons';
import {
  Button,
  Input,
  InputNumber,
  message,
  Modal,
  Space,
  TypographyText,
} from 'antdv-next';
import dayjs from 'dayjs';

const props = defineProps<{
  open: boolean;
  policy?: DocumentPolicy;
  record?: DocumentItem;
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const submitting = ref(false);
const password = ref('');
const maxVisit = ref<null | number>(null);
const expireDays = ref<null | number>(null);
const createdLink = ref('');

const defaultDays = computed(() => props.policy?.shareDefaultExpireDays ?? 7);
const maxDays = computed(() => props.policy?.shareMaxExpireDays ?? 365);

function reset() {
  password.value = '';
  maxVisit.value = null;
  expireDays.value = defaultDays.value;
  createdLink.value = '';
}

function close() {
  emit('update:open', false);
}

async function submit() {
  if (!props.record) {
    return;
  }
  const days = expireDays.value ?? defaultDays.value;
  if (days < 1 || days > maxDays.value) {
    message.warning(`分享有效期需在 1–${maxDays.value} 天之间`);
    return;
  }

  submitting.value = true;
  try {
    const created = await documentApi.documentShareCreate({
      documentId: props.record.id,
      expireTime: dayjs().add(days, 'day').toISOString(),
      maxVisit:
        maxVisit.value && maxVisit.value > 0 ? String(maxVisit.value) : null,
      password: password.value.trim() || null,
    });
    createdLink.value = buildShareUrl(import.meta.env.BASE_URL, created.shareCode);
    message.success('分享已创建，可复制链接发送');
  } catch (error) {
    message.error(error instanceof Error ? error.message : '创建分享失败');
  } finally {
    submitting.value = false;
  }
}

async function copyLink() {
  try {
    await navigator.clipboard.writeText(createdLink.value);
    message.success('分享链接已复制');
  } catch {
    message.error('复制分享链接失败，请手动复制');
  }
}

function handleOpenChange(value: boolean) {
  if (value) {
    reset();
  }
  emit('update:open', value);
}
</script>

<template>
  <Modal
    :confirm-loading="submitting"
    :open="open"
    :title="`分享文档：${record?.name ?? ''}`"
    ok-text="创建分享"
    width="520px"
    @cancel="close"
    @ok="submit"
    @update:open="handleOpenChange"
  >
    <div v-if="createdLink" class="space-y-3">
      <TypographyText type="secondary">
        链接已生成，任何持有链接的人都能在有效期内访问。
      </TypographyText>
      <Input :value="createdLink" readonly>
        <template #suffix>
          <Button type="link" @click="copyLink">
            <template #icon><CopyOutlined /></template>
            复制
          </Button>
        </template>
      </Input>
    </div>
    <div v-else class="space-y-4">
      <div>
        <div class="mb-1 text-sm">有效期（天）</div>
        <InputNumber
          v-model:value="expireDays"
          :max="maxDays"
          :min="1"
          class="w-full"
          placeholder="请输入有效期"
        />
      </div>
      <div>
        <div class="mb-1 text-sm">访问密码（可选）</div>
        <Input
          v-model:value="password"
          allow-clear
          placeholder="留空表示无需密码"
        />
      </div>
      <div>
        <div class="mb-1 text-sm">最大访问次数（可选）</div>
        <InputNumber
          v-model:value="maxVisit"
          :min="1"
          class="w-full"
          placeholder="留空表示不限次数"
        />
      </div>
      <TypographyText type="secondary">
        移除文档或归档后，分享链接会立即失效；恢复文档不会自动恢复链接。
      </TypographyText>
    </div>
    <template #footer>
      <Space>
        <Button @click="close">关闭</Button>
        <Button
          v-if="createdLink"
          type="primary"
          @click="copyLink"
        >
          复制链接
        </Button>
        <Button
          v-else
          :loading="submitting"
          type="primary"
          @click="submit"
        >
          创建分享
        </Button>
      </Space>
    </template>
  </Modal>
</template>
