<script setup lang="ts">
import type { DocumentItem } from '@/api/document/model';

import { computed, ref } from 'vue';

import { documentPolicy, documentShareCreate } from '@/api/document';
import { useVbenModal } from '@/components';
import { buildShareUrl, errorMessage } from '@/views/document/shared';
import { FORM_LABEL_COL } from '@mud/foundation';
import {
  Button,
  Form,
  FormItem,
  Input,
  InputNumber,
  message,
} from 'antdv-next';

interface DocumentSharePayload {
  documents?: DocumentItem[];
}

interface CreatedShare {
  name: string;
  url: string;
}

const documents = ref<DocumentItem[]>([]);
const maxExpireDays = ref(365);
const createdShares = ref<CreatedShare[]>([]);
const failures = ref<string[]>([]);
const completed = ref(false);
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
    createdShares.value = [];
    failures.value = [];
    completed.value = false;
    void loadPolicy();
    return null;
  },
  onConfirm: handleConfirm,
});

async function loadPolicy() {
  try {
    const policy = await documentPolicy();
    maxExpireDays.value = policy.shareMaxExpireDays || 365;
    formData.value.expireDays = Math.min(
      policy.shareDefaultExpireDays || 7,
      maxExpireDays.value,
    );
  } catch {
    // 策略获取失败时沿用默认值，提交仍由后端校验。
  }
}

async function copyLink(url: string) {
  try {
    await navigator.clipboard.writeText(url);
    message.success('链接已复制');
  } catch (caught) {
    message.error(errorMessage(caught, '复制链接失败'));
  }
}

async function handleConfirm() {
  if (completed.value) {
    await modalApi.close();
    return;
  }
  if (documents.value.length === 0) {
    return;
  }
  if (formData.value.expireDays > maxExpireDays.value) {
    message.error(`有效期不能超过 ${maxExpireDays.value} 天`);
    return;
  }
  modalApi.lock(true);
  try {
    const expireTime = new Date(
      Date.now() + formData.value.expireDays * 24 * 60 * 60 * 1000,
    ).toISOString();
    const results = await Promise.allSettled(
      documents.value.map(async (document) => ({
        document,
        result: await documentShareCreate({
          documentId: document.id,
          expireTime,
          maxVisit:
            formData.value.maxVisit === null
              ? null
              : String(formData.value.maxVisit),
          password: formData.value.password.trim() || null,
        }),
      })),
    );
    createdShares.value = [];
    failures.value = [];
    results.forEach((item, index) => {
      if (item.status === 'fulfilled') {
        createdShares.value.push({
          name: item.value.document.name,
          url: buildShareUrl(item.value.result.shareCode),
        });
      } else {
        failures.value.push(
          `${documents.value[index]?.name ?? '文档'}：${errorMessage(item.reason, '创建失败')}`,
        );
      }
    });
    completed.value = true;
    if (createdShares.value.length === 0) {
      message.error('分享创建失败');
      await modalApi.close();
      return;
    }
    if (failures.value.length === 0) {
      message.success(`已创建 ${createdShares.value.length} 个分享`);
    } else {
      message.warning(
        `成功 ${createdShares.value.length} 个，失败 ${failures.value.length} 个`,
      );
    }
  } catch (caught) {
    message.error(errorMessage(caught, '创建分享失败'));
  } finally {
    modalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title">
    <div v-if="completed" class="flex flex-col gap-3">
      <div class="text-muted-foreground text-xs">
        分享已创建，可立即复制链接；关闭弹窗后也可在「分享管理」中查看。
      </div>
      <div
        v-for="item in createdShares"
        :key="item.url"
        class="flex items-center gap-2"
      >
        <span class="min-w-0 flex-1 truncate text-sm" :title="item.url">
          {{ item.name }}：{{ item.url }}
        </span>
        <Button size="small" type="link" @click="copyLink(item.url)">
          复制
        </Button>
      </div>
      <div v-if="failures.length" class="text-xs text-red-500">
        <div v-for="item in failures" :key="item">{{ item }}</div>
      </div>
    </div>
    <Form v-else :label-col="FORM_LABEL_COL" :model="formData">
      <div class="text-muted-foreground mb-3 text-xs">
        分享链接仅包含高熵分享码；提取码通过 POST Body 提交，不进入 URL。
      </div>
      <FormItem label="有效期（天）" name="expireDays">
        <InputNumber
          v-model:value="formData.expireDays"
          class="w-full"
          :max="maxExpireDays"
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
