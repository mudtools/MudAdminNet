<script setup lang="ts">
import type {
  AiKnowledgeDocument,
  AiKnowledgeOcrMode,
} from '@/api/ai/knowledge/model';
import type {
  UploadTask,
  UploadTaskStatus,
} from '@/stores/modules/ai-knowledge-upload';

import { computed, h, onBeforeUnmount, ref, watch } from 'vue';

import { aiKnowledgeDocuments, aiKnowledgeLimits } from '@/api/ai/knowledge';
import { useAiKnowledgeUploadStore } from '@/stores';
import { RedoOutlined } from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import {
  Alert,
  Button,
  message,
  Modal,
  Progress,
  Select,
  Tag,
  Tooltip,
  Upload,
} from 'antdv-next';

import { formatSize } from '../utils/helpers';

const props = defineProps<{
  defaultOcrMode: AiKnowledgeOcrMode;
  disabled?: boolean;
  knowledgeId: string;
  knowledgeName: string;
  open: boolean;
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const UploadDragger = Upload.Dragger;

const uploadStore = useAiKnowledgeUploadStore();

/** 本次上传的解析档位：初始化取库级默认，上传前可临时覆盖；只影响之后入队的任务 */
const ocrMode = ref<AiKnowledgeOcrMode>(props.defaultOcrMode);
watch(
  () => props.defaultOcrMode,
  (mode) => {
    ocrMode.value = mode;
  },
);
watch(
  () => props.knowledgeId,
  () => {
    ocrMode.value = props.defaultOcrMode;
    selectionBuffer = [];
  },
);

const ocrModeOptions = computed(() => [
  { label: t('pages.ai.knowledge.ocrModeBasic'), value: 'Basic' },
  { label: t('pages.ai.knowledge.ocrModeEnhanced'), value: 'Enhanced' },
  { label: t('pages.ai.knowledge.ocrModeVision'), value: 'Vision' },
]);

const limits = ref<null | {
  allowedExtensions: string[];
  maxDocumentBytes: number;
}>(null);
/** 上传限制拉取失败时提示「将由服务端校验」，避免用户传完才被拒 */
const limitsFailed = ref(false);
void aiKnowledgeLimits()
  .then((value) => {
    limits.value = value;
    limitsFailed.value = false;
  })
  .catch(() => {
    limits.value = null;
    limitsFailed.value = true;
  });

const limitsHint = computed(() => {
  const current = limits.value;
  if (!current) {
    return '';
  }
  const maxMb = (current.maxDocumentBytes / 1024 / 1024).toFixed(1);
  return t('pages.ai.knowledge.uploadLimitsHint', {
    size: maxMb,
    types: current.allowedExtensions.join('、'),
  });
});

const tasks = computed(() => uploadStore.tasksOf(props.knowledgeId));

const summary = computed(() => {
  const list = tasks.value;
  const succeeded = list.filter((task) => task.status === 'success').length;
  const failed = list.filter((task) => task.status === 'failed').length;
  return {
    done: succeeded + failed,
    failed,
    succeeded,
    total: list.length,
  };
});

const percent = computed(() =>
  summary.value.total === 0
    ? 0
    : Math.round((summary.value.done / summary.value.total) * 100),
);

const statusMeta: Record<UploadTaskStatus, { color: string; key: string }> = {
  failed: { color: 'red', key: 'uploadQueueStatusFailed' },
  queued: { color: 'default', key: 'uploadQueueStatusQueued' },
  success: { color: 'green', key: 'uploadQueueStatusSuccess' },
  uploading: { color: 'processing', key: 'uploadQueueStatusUploading' },
};

// —— 文件选择与查重 ——
// 多选时 antd 会逐个调用 before-upload，这里先在缓冲里合并，再统一查重、一次确认。
let selectionBuffer: File[] = [];
let selectionTimer: null | ReturnType<typeof setTimeout> = null;
let flushing = false;

function scheduleFlush() {
  if (selectionTimer !== null) {
    return;
  }
  selectionTimer = setTimeout(() => {
    selectionTimer = null;
    void flushSelection();
  }, 0);
}

function beforeUpload(file: File) {
  if (props.disabled) {
    return false;
  }
  const current = limits.value;
  if (current) {
    const extension = `.${file.name.split('.').pop()?.toLowerCase() ?? ''}`;
    if (!current.allowedExtensions.includes(extension)) {
      message.error(
        t('pages.ai.knowledge.fileTypeUnsupported', {
          types: current.allowedExtensions.join('、'),
        }),
      );
      return false;
    }
    if (file.size > current.maxDocumentBytes) {
      const maxMb = (current.maxDocumentBytes / 1024 / 1024).toFixed(1);
      message.error(t('pages.ai.knowledge.fileTooLarge', { size: maxMb }));
      return false;
    }
  }
  selectionBuffer.push(file);
  scheduleFlush();
  return false;
}

/** 返回本次选择中「库内已存在同名同大小文档」的下标集合；查询失败按非重复降级 */
async function findDuplicateIndexes(files: File[]): Promise<Set<number>> {
  const indexes = new Set<number>();
  const rowsByName = new Map<string, AiKnowledgeDocument[] | null>();
  for (const [index, file] of files.entries()) {
    let rows = rowsByName.get(file.name);
    if (rows === undefined) {
      try {
        const resp = await aiKnowledgeDocuments(props.knowledgeId, {
          keyword: file.name,
          pageNum: 1,
          pageSize: 200,
        });
        rows = resp?.rows ?? [];
      } catch {
        rows = null;
      }
      rowsByName.set(file.name, rows);
    }
    if (
      rows?.some(
        (row) => row.fileName === file.name && row.fileSize === file.size,
      )
    ) {
      indexes.add(index);
    }
  }
  return indexes;
}

function confirmDuplicates(files: File[]): Promise<boolean> {
  const names = files
    .slice(0, 3)
    .map((file) => file.name)
    .join('、');
  return new Promise((resolve) => {
    Modal.confirm({
      cancelText: t('pages.ai.knowledge.duplicateBatchSkip'),
      content: t('pages.ai.knowledge.duplicateBatchTip', {
        count: files.length,
        names: files.length > 3 ? `${names}…` : names,
      }),
      okText: t('pages.ai.knowledge.duplicateBatchContinue'),
      onCancel: () => resolve(false),
      onOk: () => resolve(true),
      title: t('pages.ai.knowledge.uploadDocument'),
    });
  });
}

async function flushSelection() {
  if (flushing) {
    scheduleFlush();
    return;
  }
  if (selectionBuffer.length === 0) {
    return;
  }
  const files = selectionBuffer;
  selectionBuffer = [];
  flushing = true;
  try {
    const duplicateIndexes = await findDuplicateIndexes(files);
    let toUpload = files;
    if (duplicateIndexes.size > 0) {
      const duplicates = files.filter((_, index) =>
        duplicateIndexes.has(index),
      );
      const keepDuplicates = await confirmDuplicates(duplicates);
      if (!keepDuplicates) {
        toUpload = files.filter((_, index) => !duplicateIndexes.has(index));
      }
    }
    if (toUpload.length > 0) {
      void uploadStore.enqueue(props.knowledgeId, toUpload, ocrMode.value);
    }
  } finally {
    flushing = false;
    if (selectionBuffer.length > 0) {
      scheduleFlush();
    }
  }
}

function handleRetry(task: UploadTask) {
  void uploadStore.retry(props.knowledgeId, task.id);
}

function handleClear() {
  uploadStore.clear(props.knowledgeId);
}

function close() {
  emit('update:open', false);
}

onBeforeUnmount(() => {
  if (selectionTimer !== null) {
    clearTimeout(selectionTimer);
    selectionTimer = null;
  }
});
</script>

<template>
  <Modal
    :footer="null"
    :open="open"
    :title="$t('pages.ai.knowledge.uploadDocument')"
    width="44rem"
    @cancel="close"
  >
    <div class="flex flex-col gap-3">
      <Alert
        v-if="limitsFailed"
        :message="$t('pages.ai.knowledge.limitsUnavailable')"
        show-icon
        type="warning"
      />
      <Alert
        :message="$t('pages.ai.knowledge.uploadModalHint')"
        show-icon
        type="info"
      />

      <div class="flex flex-wrap items-center gap-3">
        <Tooltip :title="$t('pages.ai.knowledge.uploadOcrModeTip')">
          <Select
            v-model:value="ocrMode"
            :disabled="disabled"
            :options="ocrModeOptions"
            class="w-32"
          />
        </Tooltip>
        <span v-if="limitsHint" class="text-muted-foreground text-xs">
          {{ limitsHint }}
        </span>
      </div>

      <UploadDragger
        :accept="limits?.allowedExtensions.join(',') ?? ''"
        :before-upload="beforeUpload"
        :disabled="disabled"
        :multiple="true"
        :show-upload-list="false"
      >
        <div class="flex flex-col items-center gap-1 py-2">
          <span class="icon-[lucide--cloud-upload] text-primary size-8"></span>
          <span class="text-sm">
            {{ $t('pages.ai.knowledge.uploadDocument') }}
          </span>
          <span class="text-muted-foreground text-xs">
            {{ knowledgeName }}
          </span>
        </div>
      </UploadDragger>

      <div
        v-if="tasks.length > 0"
        class="bg-muted/30 space-y-2 rounded-lg px-3 py-2"
      >
        <div class="flex flex-wrap items-center justify-between gap-2">
          <div class="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs">
            <span class="font-medium">
              {{ $t('pages.ai.knowledge.uploadQueueTitle') }}
            </span>
            <span class="text-muted-foreground">
              {{
                $t('pages.ai.knowledge.uploadQueueProgress', {
                  done: summary.done,
                  total: summary.total,
                })
              }}
            </span>
            <span class="text-emerald-600">
              {{
                $t('pages.ai.knowledge.uploadQueueSucceeded', {
                  count: summary.succeeded,
                })
              }}
            </span>
            <span v-if="summary.failed > 0" class="text-red-500">
              {{
                $t('pages.ai.knowledge.uploadQueueFailed', {
                  count: summary.failed,
                })
              }}
            </span>
          </div>
          <Button
            :disabled="summary.done === 0"
            size="small"
            type="link"
            @click="handleClear"
          >
            {{ $t('pages.ai.knowledge.clearRecords') }}
          </Button>
        </div>

        <Progress
          :percent="percent"
          :show-info="false"
          class="!m-0"
          size="small"
        />

        <div class="flex max-h-64 flex-col gap-1 overflow-y-auto pr-1">
          <div
            v-for="task in tasks"
            :key="task.id"
            class="bg-background/60 flex items-center gap-2 rounded px-2 py-1.5 text-xs"
          >
            <Tag :color="statusMeta[task.status].color">
              {{ $t(`pages.ai.knowledge.${statusMeta[task.status].key}`) }}
            </Tag>
            <div class="flex min-w-0 flex-1 flex-col gap-0.5">
              <div class="flex min-w-0 items-center justify-between gap-2">
                <span class="min-w-0 truncate" :title="task.name">
                  {{ task.name }}
                </span>
                <span class="text-muted-foreground shrink-0">
                  {{ formatSize(task.size) }}
                </span>
              </div>
              <div
                v-if="task.status === 'uploading'"
                class="flex items-center gap-2"
              >
                <Progress
                  :percent="task.progress"
                  :show-info="false"
                  class="!m-0 flex-1"
                  size="small"
                />
                <span class="text-muted-foreground shrink-0 tabular-nums">
                  {{ task.progress }}%
                </span>
              </div>
              <span
                v-else-if="task.status === 'failed' && task.error"
                class="truncate text-red-500"
                :title="task.error"
              >
                {{ task.error }}
              </span>
            </div>
            <Button
              v-if="task.status === 'failed'"
              :icon="h(RedoOutlined)"
              size="small"
              type="link"
              @click="handleRetry(task)"
            >
              {{ $t('pages.ai.knowledge.retry') }}
            </Button>
          </div>
        </div>
      </div>
      <div v-else class="text-muted-foreground py-3 text-center text-xs">
        {{ $t('pages.ai.knowledge.uploadListEmpty') }}
      </div>

      <div class="flex justify-end">
        <Button @click="close">
          {{ $t('pages.ai.knowledge.uploadModalClose') }}
        </Button>
      </div>
    </div>
  </Modal>
</template>
