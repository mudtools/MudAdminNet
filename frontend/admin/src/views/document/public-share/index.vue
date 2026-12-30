<script setup lang="ts">
import type { DocumentPublicShare } from '@/api/document/model';

import { computed, h, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute } from 'vue-router';

import {
  documentPublicShareContent,
  documentPublicShareResolve,
} from '@/api/document';
import { useVbenModal } from '@/components';
import { downloadFileFromBlob } from '@/utils/download';
import { errorMessage, formatFileSize } from '@/views/document/shared';
import {
  DownloadOutlined,
  EyeOutlined,
  ReloadOutlined,
} from '@antdv-next/icons';
import { formatDateTime } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';
import { Alert, Button, Card, Input, message, Spin } from 'antdv-next';

import sharePreviewModal from './share-preview-modal.vue';

defineOptions({ name: 'DocumentPublicShare' });

const { t } = useMudI18n();

const route = useRoute();
const code = computed(() => String(route.params.code || '').trim());
const password = ref('');
const share = ref<DocumentPublicShare | null>(null);
const resolving = ref(false);
const downloading = ref(false);
const error = ref('');

const [SharePreviewModal, sharePreviewModalApi] = useVbenModal({
  connectedComponent: sharePreviewModal,
});

// 需要提取码时后端只回传 requiresPassword 信号（不含文件元数据），
// 因此"尚未校验通过"既包括没有响应，也包括响应里没有文件名。
const needPassword = computed(
  () => !share.value || (share.value.requiresPassword && !share.value.fileName),
);

/** 切换分享码时只采纳最后一次解析结果，避免旧码响应覆盖新页面 */
let latestResolveId = 0;

async function resolveShare() {
  if (!code.value) {
    error.value = t('pages.document.publicShare.invalidCode');
    return;
  }
  const requestId = ++latestResolveId;
  resolving.value = true;
  error.value = '';
  share.value = null;
  try {
    const resolved = await documentPublicShareResolve({
      code: code.value,
      password: password.value.trim() || null,
    });
    if (requestId === latestResolveId) {
      share.value = resolved;
    }
  } catch (caught) {
    if (requestId === latestResolveId) {
      error.value = errorMessage(
        caught,
        t('pages.document.publicShare.resolveFailed'),
      );
    }
  } finally {
    if (requestId === latestResolveId) {
      resolving.value = false;
    }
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
    message.error(
      errorMessage(caught, t('pages.document.publicShare.downloadFailed')),
    );
  } finally {
    downloading.value = false;
  }
}

function resetShare() {
  password.value = '';
  share.value = null;
  error.value = '';
}

function openPreview() {
  if (!share.value) {
    return;
  }
  sharePreviewModalApi.setData({
    code: code.value,
    password: password.value,
    share: share.value,
  });
  sharePreviewModalApi.open();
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
          <div class="text-xl font-semibold">
            {{ $t('pages.document.publicShare.title') }}
          </div>
          <div class="text-muted-foreground mt-1 text-xs">
            {{ $t('pages.document.publicShare.hint') }}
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
                {{ $t('pages.document.publicShare.passwordRequiredHint') }}
              </div>
              <div class="mb-1 text-sm">
                {{ $t('pages.document.publicShare.accessCode') }}
              </div>
              <Input
                v-model:value="password"
                :maxlength="50"
                autocomplete="off"
                :placeholder="
                  $t('pages.document.publicShare.passwordPlaceholder')
                "
                type="password"
              />
            </div>
            <Button :loading="resolving" html-type="submit" type="primary">
              {{ $t('pages.document.publicShare.openShare') }}
            </Button>
          </form>

          <div v-else-if="share" class="flex flex-col gap-4">
            <div>
              <div class="text-lg font-medium">{{ share.fileName }}</div>
              <div class="text-muted-foreground mt-1 text-xs">
                {{ formatFileSize(share.fileSize) }}
                <span v-if="share.expireTime">
                  ·
                  {{
                    $t('pages.document.publicShare.expireLabel', {
                      time: formatDateTime(share.expireTime),
                    })
                  }}
                </span>
              </div>
            </div>
            <div class="flex flex-wrap gap-2">
              <Button
                :icon="h(EyeOutlined)"
                type="primary"
                @click="openPreview"
              >
                {{ $t('pages.document.publicShare.previewOnline') }}
              </Button>
              <Button
                :icon="h(DownloadOutlined)"
                :loading="downloading"
                @click="handleDownload"
              >
                {{ $t('pages.document.publicShare.downloadFile') }}
              </Button>
              <Button :icon="h(ReloadOutlined)" @click="resetShare">
                {{ $t('pages.document.publicShare.revalidate') }}
              </Button>
            </div>
          </div>
        </Spin>
      </Card>
    </div>

    <SharePreviewModal />
  </div>
</template>
