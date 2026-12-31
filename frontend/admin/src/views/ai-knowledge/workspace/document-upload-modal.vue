<script setup lang="ts">
import type {
  AiKnowledgeDocument,
  AiKnowledgeOcrMode,
} from '@/api/ai/knowledge/model';
import type { UploadTask } from '@/stores/modules/upload-queue';

import { computed, ref, watch } from 'vue';

import { aiKnowledgeDocuments, aiKnowledgeLimits } from '@/api/ai/knowledge';
import { UploadQueueModal } from '@/components/upload-queue';
import { useAiKnowledgeUploadStore } from '@/stores';
import { getDictOptions } from '@/utils/dict';
import { DictEnum } from '@mud/foundation';
import { useMudI18n } from '@mud/ui/locales';
import { Alert, Modal, Select, Tooltip } from 'antdv-next';

const props = defineProps<{
  defaultOcrMode: AiKnowledgeOcrMode;
  disabled?: boolean;
  knowledgeId: string;
  knowledgeName: string;
  open: boolean;
}>();

const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useMudI18n();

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
  },
);
const ocrModeOptions = computed(() =>
  getDictOptions(DictEnum.AI_KNOWLEDGE_OCR_MODE),
);

const limits = ref<null | {
  allowedExtensions: string[];
  legacyOfficeTargets?: Array<{ extension: string; target: string }>;
  maxDocumentBytes: number;
  rejectedExtensions?: string[];
}>(null);
/** 上传限制拉取失败时提示「将由服务端校验」，避免用户传完才被拒 */
const limitsFailed = ref(false);
async function loadLimits() {
  try {
    limits.value = await aiKnowledgeLimits();
    limitsFailed.value = false;
  } catch {
    limits.value = null;
    limitsFailed.value = true;
  }
}

/** 重新打开弹窗时清掉上次已结束的记录，并在打开时按需拉取上传限制 */
watch(
  () => props.open,
  (open) => {
    if (open) {
      uploadStore.clear(props.knowledgeId);
      void loadLimits();
    }
  },
  { immediate: true },
);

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

const acceptTypes = computed(
  () => limits.value?.allowedExtensions.join(',') ?? '',
);

const legacyOfficeTargets = computed<Record<string, string>>(() => {
  const map: Record<string, string> = {};
  for (const item of limits.value?.legacyOfficeTargets ?? []) {
    map[item.extension.toLowerCase()] = item.target;
  }
  return map;
});

function legacyOfficeTarget(extension: string): null | string {
  // 映射由后端 limits 下发，与后端拒绝逻辑共用同一份事实源，避免两端各维护一份而漂移。
  return legacyOfficeTargets.value[extension.toLowerCase()] ?? null;
}

function validateFile(file: File): null | string {
  const current = limits.value;
  if (!current) {
    return null;
  }
  const extension = `.${file.name.split('.').pop()?.toLowerCase() ?? ''}`;
  // 音视频先给专用文案，避免落入笼统的「不支持的文档类型」。
  if ((current.rejectedExtensions ?? []).includes(extension)) {
    return t('pages.ai.knowledge.fileTypeAudioVideo', { extension });
  }
  // 旧版二进制 Office：提交前给出明确转换目标，而不是等后端解析报错。
  const legacyTarget = legacyOfficeTarget(extension);
  if (legacyTarget !== null) {
    return t('pages.ai.knowledge.fileTypeLegacyOffice', {
      extension,
      target: legacyTarget,
    });
  }
  if (!current.allowedExtensions.includes(extension)) {
    return t('pages.ai.knowledge.fileTypeUnsupported', {
      types: current.allowedExtensions.join('、'),
    });
  }
  if (file.size > current.maxDocumentBytes) {
    const maxMb = (current.maxDocumentBytes / 1024 / 1024).toFixed(1);
    return t('pages.ai.knowledge.fileTooLarge', { size: maxMb });
  }
  return null;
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

async function handleFilesSelected(files: File[]) {
  const duplicateIndexes = await findDuplicateIndexes(files);
  let toUpload = files;
  if (duplicateIndexes.size > 0) {
    const duplicates = files.filter((_, index) => duplicateIndexes.has(index));
    const keepDuplicates = await confirmDuplicates(duplicates);
    if (!keepDuplicates) {
      toUpload = files.filter((_, index) => !duplicateIndexes.has(index));
    }
  }
  if (toUpload.length > 0) {
    void uploadStore.enqueue(props.knowledgeId, toUpload, ocrMode.value);
  }
}

function handleRetry(task: UploadTask) {
  void uploadStore.retry(props.knowledgeId, task.id);
}

function handleClear() {
  uploadStore.clear(props.knowledgeId);
}
</script>

<template>
  <UploadQueueModal
    :accept="acceptTypes"
    :disabled="disabled"
    :dragger-hint="knowledgeName"
    :dragger-title="$t('pages.ai.knowledge.uploadDocument')"
    :open="open"
    :process-files="handleFilesSelected"
    :tasks="tasks"
    :title="$t('pages.ai.knowledge.uploadDocument')"
    :validate="validateFile"
    @clear="handleClear"
    @retry="handleRetry"
    @update:open="emit('update:open', $event)"
  >
    <template #alerts>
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
    </template>

    <template #options>
      <div class="flex flex-wrap items-center gap-x-3 gap-y-2">
        <div class="flex items-center gap-1.5">
          <span class="text-sm font-medium">
            {{ $t('pages.ai.knowledge.uploadOcrModeLabel') }}
          </span>
          <Tooltip :title="$t('pages.ai.knowledge.uploadOcrModeTip')">
            <span
              class="icon-[lucide--circle-help] text-muted-foreground size-4 cursor-help"
            ></span>
          </Tooltip>
        </div>
        <Select
          v-model:value="ocrMode"
          :disabled="disabled"
          :options="ocrModeOptions"
          class="w-32"
        />
      </div>
    </template>

    <template #hint>
      <div v-if="limitsHint" class="text-muted-foreground text-xs">
        {{ limitsHint }}
      </div>
    </template>
  </UploadQueueModal>
</template>
