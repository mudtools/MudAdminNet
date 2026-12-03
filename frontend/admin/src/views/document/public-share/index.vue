<script setup lang="ts">
import type { DocumentPublicShare } from '@/api/document/model';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute } from 'vue-router';

import {
  documentPublicShareContent,
  documentPublicShareResolve,
} from '@/api/document';
import OfficePreview from '@/components/office-preview/index.vue';
import { downloadFileFromBlob } from '@/utils/download';
import { errorMessage, formatFileSize } from '@/views/document/shared';
import { formatDateTime } from '@mud/foundation';
import { Alert, Button, Card, Input, message, Modal, Spin } from 'antdv-next';

defineOptions({ name: 'DocumentPublicShare' });

const route = useRoute();
const code = computed(() => String(route.params.code || '').trim());
const password = ref('');
const share = ref<DocumentPublicShare | null>(null);
const resolving = ref(false);
const downloading = ref(false);
const error = ref('');
const previewOpen = ref(false);

// 需要提取码时后端只回传 requiresPassword 信号（不含文件元数据），
// 因此"尚未校验通过"既包括没有响应，也包括响应里没有文件名。
const needPassword = computed(
  () => !share.value || (share.value.requiresPassword && !share.value.fileName),
);

async function resolveShare() {
  if (!code.value) {
    error.value = '分享码无效';
    return;
  }
  resolving.value = true;
  error.value = '';
  share.value = null;
  try {
    share.value = await documentPublicShareResolve({
      code: code.value,
      password: password.value.trim() || null,
    });
  } catch (caught) {
    error.value = errorMessage(caught, '分享不存在或已失效');
  } finally {
    resolving.value = false;
  }
}

async function handleDownload() {
  if (!share.value) {
    return;
  }
  downloading.value = true;
  try {
    const blob = await documentPublicShareContent({
      code: code.value,
      download: true,
      password: password.value.trim() || null,
    });
    downloadFileFromBlob({ fileName: share.value.fileName, source: blob });
  } catch (caught) {
    message.error(errorMessage(caught, '分享内容下载失败'));
  } finally {
    downloading.value = false;
  }
}

function resetShare() {
  password.value = '';
  share.value = null;
  error.value = '';
}

watch(
  code,
  () => {
    password.value = '';
    void resolveShare();
  },
  { immediate: true },
);

onBeforeUnmount(() => {
  password.value = '';
});
</script>

<template>
  <div class="bg-background text-foreground min-h-screen px-4 py-10">
    <div class="mx-auto w-full max-w-3xl">
      <Card class="mx-auto max-w-xl">
        <div class="mb-5 text-center">
          <div class="text-xl font-semibold">文档分享</div>
          <div class="text-muted-foreground mt-1 text-xs">
            分享码仅用于访问校验，提取码不会出现在链接中。
          </div>
        </div>

        <Alert
          v-if="error"
          class="mb-4"
          :message="error"
          type="error"
          show-icon
        />
        <Spin :spinning="resolving">
          <form
            v-if="needPassword"
            class="flex flex-col gap-3"
            @submit.prevent="resolveShare"
          >
            <div>
              <div
                v-if="share?.requiresPassword"
                class="text-muted-foreground mb-1 text-xs"
              >
                该分享已设置提取码，请输入后打开。
              </div>
              <div class="mb-1 text-sm">提取码</div>
              <Input
                v-model:value="password"
                :maxlength="50"
                autocomplete="off"
                placeholder="分享人未设置提取码时可留空"
                type="password"
              />
            </div>
            <Button :loading="resolving" html-type="submit" type="primary">
              打开分享
            </Button>
          </form>

          <div v-else-if="share" class="flex flex-col gap-4">
            <div>
              <div class="text-lg font-medium">{{ share.fileName }}</div>
              <div class="text-muted-foreground mt-1 text-xs">
                {{ formatFileSize(share.fileSize) }}
                <span v-if="share.expireTime">
                  · 有效期至 {{ formatDateTime(share.expireTime) }}
                </span>
              </div>
            </div>
            <div class="flex flex-wrap gap-2">
              <Button type="primary" @click="previewOpen = true"
                >在线预览</Button
              >
              <Button :loading="downloading" @click="handleDownload"
                >下载文件</Button
              >
              <Button @click="resetShare">重新校验</Button>
            </div>
          </div>
        </Spin>
      </Card>
    </div>

    <Modal
      :footer="null"
      :open="previewOpen"
      title="分享文档预览"
      width="1080px"
      @cancel="previewOpen = false"
    >
      <OfficePreview
        v-if="share && previewOpen"
        :file-name="share.fileName"
        :file-size="share.fileSize"
        :file-suffix="share.fileSuffix"
        :password="password"
        :share-code="code"
      />
    </Modal>
  </div>
</template>
