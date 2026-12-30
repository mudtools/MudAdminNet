<script setup lang="ts">
import type { DocumentCategory, DocumentPolicy } from '@/api/document/model';
import type { UploadTask } from '@/stores/modules/upload-queue';

import { computed, ref, watch } from 'vue';

import { documentPolicy } from '@/api/document';
import { UploadQueueModal } from '@/components/upload-queue';
import { DOCUMENT_UPLOAD_SCOPE, useDocumentUploadStore } from '@/stores';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';
import { formatFileSize } from '@/views/document/shared';
import { useMudI18n } from '@mud/ui/locales';
import { Alert, message, Select } from 'antdv-next';

const props = defineProps<{
  categories: DocumentCategory[];
  defaultCategoryId?: string;
  defaultTagIds?: string[];
  open: boolean;
  tagOptions: { label: string; value: string }[];
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useMudI18n();

const uploadStore = useDocumentUploadStore();

/** 本次批次共享的分类与标签：入队时写入每个任务的 payload，重试沿用同一组元数据 */
const categoryId = ref('');
const tagIds = ref<string[]>([]);
const policy = ref<DocumentPolicy>();
const policyFailed = ref(false);

function applyDefaults() {
  categoryId.value = props.defaultCategoryId || props.categories[0]?.id || '';
  tagIds.value = [...(props.defaultTagIds ?? [])];
}

/** 弹窗快速开关时只采纳最后一次策略请求的结果 */
let latestPolicyId = 0;

async function loadPolicy() {
  const requestId = ++latestPolicyId;
  try {
    const loaded = await documentPolicy();
    if (requestId === latestPolicyId) {
      policy.value = loaded;
      policyFailed.value = false;
    }
  } catch {
    if (requestId === latestPolicyId) {
      policy.value = undefined;
      policyFailed.value = true;
    }
  }
}

watch(
  () => props.open,
  (open) => {
    if (!open) {
      return;
    }
    // 重新打开时清掉上次已结束的记录，尚未完成的任务仍保留在后台队列中
    uploadStore.clear(DOCUMENT_UPLOAD_SCOPE);
    applyDefaults();
    void loadPolicy();
  },
  { immediate: true },
);

// 分类树晚于弹窗打开返回时补上默认分类，不覆盖用户已选值
watch(
  () => props.categories,
  (list) => {
    if (props.open && !categoryId.value && list.length > 0) {
      categoryId.value = props.defaultCategoryId || list[0]?.id || '';
    }
  },
);

const acceptTypes = computed(() => {
  const allowed = policy.value?.allowedExtensions ?? [];
  return allowed.length > 0 ? allowed.join(',') : '';
});

const limitsHint = computed(() => {
  const current = policy.value;
  if (!current) {
    return '';
  }
  const maxBytes = Number(current.maxUploadBytes) || 0;
  const types = current.allowedExtensions.join('、');
  if (maxBytes > 0 && types) {
    return t('pages.document.list.uploadLimitsHint', {
      size: formatFileSize(maxBytes),
      types,
    });
  }
  if (maxBytes > 0) {
    return t('pages.document.list.uploadSizeHint', {
      size: formatFileSize(maxBytes),
    });
  }
  return '';
});

const tasks = computed(() => uploadStore.tasksOf(DOCUMENT_UPLOAD_SCOPE));

/** 上传前预检：非法类型/超限/空文件在选择阶段即提示，避免整份文件上传后才被服务端拒绝 */
function validateFile(file: File): null | string {
  const allowed = policy.value?.allowedExtensions ?? [];
  const suffix = `.${
    (file.name.includes('.') ? file.name.split('.').pop() : '') ?? ''
  }`.toLowerCase();
  if (allowed.length > 0 && !allowed.includes(suffix)) {
    return t('pages.document.list.unsupportedType', {
      suffix: suffix === '.' ? t('pages.document.list.noExtension') : suffix,
    });
  }
  const maxBytes = Number(policy.value?.maxUploadBytes) || 0;
  if (maxBytes > 0 && file.size > maxBytes) {
    return t('pages.document.list.fileSizeExceeded', {
      size: formatFileSize(maxBytes),
    });
  }
  if (file.size <= 0) {
    return t('pages.document.list.emptyFileNotAllowed');
  }
  return null;
}

function handleFilesSelected(files: File[]) {
  if (!categoryId.value) {
    message.error(t('pages.document.list.selectCategoryRequired'));
    return;
  }
  void uploadStore.enqueue(DOCUMENT_UPLOAD_SCOPE, files, {
    categoryId: categoryId.value,
    tagIds: [...tagIds.value],
  });
}

function handleRetry(task: UploadTask) {
  void uploadStore.retry(DOCUMENT_UPLOAD_SCOPE, task.id);
}

function handleClear() {
  uploadStore.clear(DOCUMENT_UPLOAD_SCOPE);
}
</script>

<template>
  <UploadQueueModal
    :accept="acceptTypes"
    :dragger-title="$t('pages.document.list.uploadDocument')"
    :open="open"
    :process-files="handleFilesSelected"
    :tasks="tasks"
    :title="$t('pages.document.list.uploadDocument')"
    :validate="validateFile"
    @clear="handleClear"
    @retry="handleRetry"
    @update:open="emit('update:open', $event)"
  >
    <template #alerts>
      <Alert
        v-if="policyFailed"
        :message="$t('pages.document.list.limitsUnavailable')"
        show-icon
        type="warning"
      />
      <Alert
        :message="$t('pages.document.list.uploadModalHint')"
        show-icon
        type="info"
      />
    </template>

    <template #options>
      <div class="grid grid-cols-[auto_1fr] items-center gap-x-3 gap-y-2">
        <span class="text-sm font-medium">
          {{ $t('pages.document.list.category') }}
        </span>
        <DocumentCategorySelect
          v-model:value="categoryId"
          :categories="categories"
          :placeholder="$t('pages.document.list.selectCategoryPlaceholder')"
        />
        <span class="text-sm font-medium">
          {{ $t('pages.document.list.tags') }}
        </span>
        <Select
          v-model:value="tagIds"
          allow-clear
          class="w-full"
          mode="multiple"
          option-filter-prop="label"
          :options="tagOptions"
          :placeholder="$t('pages.document.list.tagPlaceholder')"
          show-search
        />
      </div>
    </template>

    <template #hint>
      <div
        class="text-muted-foreground flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1 text-xs wrap-anywhere"
      >
        <span v-if="limitsHint">{{ limitsHint }}</span>
        <span>{{ $t('pages.document.list.uploadMetaHint') }}</span>
        <!-- 与系统 OSS 文件管理做心智区分：此处仅承载业务文档 -->
        <span>{{ $t('pages.document.list.uploadOssHint') }}</span>
      </div>
    </template>
  </UploadQueueModal>
</template>
