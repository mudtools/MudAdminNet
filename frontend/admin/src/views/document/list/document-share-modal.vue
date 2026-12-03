<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { computed, ref } from 'vue';

import { documentShareCreate } from '@/api/document';
import { useVbenModal } from '@/components';
import { errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Form, FormItem, Input, InputNumber, message } from 'antdv-next';

interface DocumentSharePayload {
  documents?: DocumentItem[];
}

const documents = ref<DocumentItem[]>([]);
const formData = ref<{
  expireDays: number;
  maxVisit: null | number;
  password: string;
}>({
  expireDays: 7,
  maxVisit: null,
  password: '',
});

const title = computed(() =>
  documents.value.length > 1
    ? `批量分享 ${documents.value.length} 个文档`
    : '创建分享',
);

const [BasicModal, modalApi] = useVbenModal({
  width: 520,
  onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = modalApi.getData<DocumentSharePayload>();
    documents.value = data.documents ?? [];
    formData.value = { expireDays: 7, maxVisit: null, password: '' };
    return null;
  },
  onConfirm: handleConfirm,
});

async function handleConfirm() {
  if (documents.value.length === 0) {
    return;
  }
  modalApi.lock(true);
  try {
    const expireTime = new Date(
      Date.now() + formData.value.expireDays * 24 * 60 * 60 * 1000,
    ).toISOString();
    const results = await Promise.allSettled(
      documents.value.map((document) =>
        documentShareCreate({
          documentId: document.id,
          expireTime,
          maxVisit:
            formData.value.maxVisit === null
              ? null
              : String(formData.value.maxVisit),
          password: formData.value.password.trim() || null,
        }),
      ),
    );
    const successCount = results.filter(
      (item) => item.status === 'fulfilled',
    ).length;
    const failedCount = results.length - successCount;
    if (failedCount === 0) {
      message.success(`已创建 ${successCount} 个分享`);
    } else {
      message.error(`成功创建 ${successCount} 个，失败 ${failedCount} 个`);
    }
    await modalApi.close();
  } catch (caught) {
    message.error(errorMessage(caught, '创建分享失败'));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
    <Form :label-col="FORM_LABEL_COL" :model="formData">
      <div class="text-muted-foreground mb-3 text-xs">
        分享链接仅包含高熵分享码；提取码通过 POST Body 提交，不进入 URL。
      </div>
      <FormItem label="有效期（天）" name="expireDays">
        <InputNumber
          v-model:value="formData.expireDays"
          class="w-full"
          :max="365"
          :min="1"
        />
      </FormItem>
      <FormItem label="最大访问次数" name="maxVisit">
        <InputNumber
          v-model:value="formData.maxVisit"
          class="w-full"
          :min="1"
          placeholder="不限制"
        />
      </FormItem>
      <FormItem label="提取码" name="password">
        <Input
          v-model:value="formData.password"
          allow-clear
          :maxlength="50"
          placeholder="留空表示无需提取码"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
