<script setup lang="ts">
import { computed, ref } from 'vue';

import { Icon, Popup } from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { $t as t } from '@/locales';
import { DocumentPreviewContent } from '@mud/documents/preview';
import { documentPreviewHeaderInfo } from '@mud/foundation/document';

import './preview-compat.css';

/**
 * APP 文档预览弹层。
 *
 * 内容渲染仍复用共享包 `@mud/documents/preview`（PC 与 APP 同一套渲染器），
 * 只把外壳换成 APP 的令牌与 Mud* 状态组件；共享包模板上的 Tailwind 原子类
 * 由同目录的 `preview-compat.css` 在 `.mud-doc-preview` 作用域内补齐等价 CSS。
 */
const props = defineProps<{
  documentId?: string;
  fileName?: string;
  fileSize?: null | number | string;
  fileSuffix?: string;
  recycled?: boolean;
  show: boolean;
}>();

const emit = defineEmits<{ 'update:show': [value: boolean] }>();

const api = useDocumentApi();
// 状态由共享组件暴露；必须始终挂载（v-show 而非 v-if），否则拿不到 status 会卡在加载态
const contentRef = ref<InstanceType<typeof DocumentPreviewContent>>();

const status = computed(() => contentRef.value?.status ?? 'loading');
const statusMessage = computed(() => contentRef.value?.statusMessage ?? '');

const header = computed(() =>
  documentPreviewHeaderInfo(
    props.fileName || t('pages.app.documents.preview.title'),
    props.fileSuffix,
    props.fileSize ?? undefined,
  ),
);

/** 不支持 / 超阈值 / 旧版 Excel：内容不可渲染，给出原因与后续动作提示 */
const unavailable = computed(
  () =>
    status.value === 'legacy-excel' ||
    status.value === 'too-large' ||
    status.value === 'unsupported',
);

function close() {
  emit('update:show', false);
}

function retry() {
  contentRef.value?.load();
}
</script>

<template>
  <Popup
    :show="show"
    position="bottom"
    round
    safe-area-inset-bottom
    teleport="body"
    :style="{ height: '90dvh' }"
    :aria-label="t('pages.app.documents.preview.title')"
    role="dialog"
    @update:show="(value: boolean) => emit('update:show', value)"
  >
    <div class="preview-shell">
      <header class="preview-header">
        <div class="preview-header__texts">
          <p class="preview-header__title">{{ header.fileName }}</p>
          <p class="preview-header__meta">{{ header.meta }}</p>
        </div>
        <button
          class="preview-header__close"
          :aria-label="t('pages.app.documents.preview.close')"
          type="button"
          @click="close"
        >
          <Icon name="cross" size="20" />
        </button>
      </header>

      <div class="preview-body">
        <div v-if="status === 'loading'" class="preview-state">
          <MudSkeleton :rows="4" variant="detail" />
        </div>
        <MudErrorState
          v-else-if="status === 'error'"
          class="preview-state"
          :message="
            statusMessage || t('pages.app.documents.preview.loadFailed')
          "
          :retry-text="t('pages.app.documents.preview.retry')"
          :title="t('pages.app.documents.preview.errorTitle')"
          @retry="retry"
        />
        <MudEmptyState
          v-else-if="unavailable"
          class="preview-state"
          :description="statusMessage"
          icon="description"
          :title="t('pages.app.documents.preview.unavailableTitle')"
        />
        <div
          v-show="status === 'ready' || status === 'empty'"
          class="preview-content mud-doc-preview"
        >
          <DocumentPreviewContent
            ref="contentRef"
            :api="api"
            :document-id="documentId"
            :file-name="fileName"
            :file-size="fileSize"
            :file-suffix="fileSuffix"
            :recycled="recycled"
          />
        </div>
      </div>
    </div>
  </Popup>
</template>

<style scoped>
.preview-shell {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
  background: var(--mud-color-surface);
}

.preview-header {
  display: flex;
  flex-shrink: 0;
  gap: var(--mud-space-3);
  align-items: center;
  justify-content: space-between;
  padding: var(--mud-space-3) var(--mud-space-2) var(--mud-space-3)
    var(--mud-mobile-page-gutter);
  border-bottom: 1px solid var(--mud-color-border);
}

.preview-header__texts {
  min-width: 0;
}

.preview-header__title {
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-lg);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.preview-header__meta {
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.preview-header__close {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text-secondary);
  background: none;
  border: 0;
  border-radius: var(--mud-radius-full);
}

.preview-header__close:active {
  background: var(--mud-color-active);
}

.preview-body {
  display: flex;
  flex: 1;
  flex-direction: column;
  min-height: 0;
  padding: var(--mud-space-3);
  overflow: hidden;
}

.preview-state {
  flex: 1;
  min-height: 0;
  overflow-y: auto;
}

.preview-content {
  flex: 1;
  min-height: 0;
  overflow: hidden;
}
</style>
