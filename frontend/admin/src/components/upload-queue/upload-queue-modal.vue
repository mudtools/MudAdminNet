<script setup lang="ts">
import type {
  UploadTask,
  UploadTaskStatus,
} from '@/stores/modules/upload-queue';

import { computed, h, onBeforeUnmount, watch } from 'vue';

import { $t } from '@/locales';
import { isRequestNotifiedError } from '@/utils/http/error';
import { RedoOutlined } from '@antdv-next/icons';
import { formatFileSize } from '@mud/foundation/document';
import { useVbenModal } from '@mud/ui/popup';
import { Button, message, Progress, Tag, Upload } from 'antdv-next';

const props = withDefaults(
  defineProps<{
    accept?: string;
    disabled?: boolean;
    draggerHint?: string;
    draggerTitle: string;
    open: boolean;
    /** 校验通过后的本次选择批次，由领域弹窗做查重/入队 */
    processFiles: (files: File[]) => Promise<void> | void;
    tasks: UploadTask[];
    title: string;
    /** 返回错误文案则拦截该文件；返回 null 放行 */
    validate?: (file: File) => null | string;
    width?: number | string;
  }>(),
  {
    accept: '',
    disabled: false,
    draggerHint: '',
    width: '44rem',
  },
);

const emit = defineEmits<{
  clear: [];
  retry: [task: UploadTask];
  'update:open': [value: boolean];
}>();

const UploadDragger = Upload.Dragger;

const [BasicModal, modalApi] = useVbenModal({
  showCancelButton: false,
  showConfirmButton: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      emit('update:open', false);
    }
  },
});

watch(
  () => props.open,
  (open) => {
    if (open) {
      modalApi.open();
    } else {
      void modalApi.close();
    }
  },
  { immediate: true },
);

const summary = computed(() => {
  const list = props.tasks;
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
  failed: { color: 'red', key: 'statusFailed' },
  queued: { color: 'default', key: 'statusQueued' },
  success: { color: 'green', key: 'statusSuccess' },
  uploading: { color: 'processing', key: 'statusUploading' },
};

// 多选时 antd 会逐个调用 before-upload，先在缓冲里合并成一次选择批次。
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
  try {
    const error = props.validate?.(file) ?? null;
    if (error) {
      message.error(error);
      return false;
    }
  } catch (caught) {
    console.error(caught);
    message.error($t('component.upload.uploadError'));
    return false;
  }
  selectionBuffer.push(file);
  scheduleFlush();
  return false;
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
    await props.processFiles(files);
  } catch (error) {
    console.error(error);
    if (!isRequestNotifiedError(error)) {
      message.error($t('component.upload.uploadError'));
    }
  } finally {
    flushing = false;
    if (selectionBuffer.length > 0) {
      scheduleFlush();
    }
  }
}

function close() {
  void modalApi.close();
}

onBeforeUnmount(() => {
  selectionBuffer = [];
  if (selectionTimer !== null) {
    clearTimeout(selectionTimer);
    selectionTimer = null;
  }
});
</script>

<template>
  <BasicModal :title="title" :width="width">
    <div class="flex flex-col gap-4">
      <slot name="alerts"></slot>

      <slot name="options"></slot>

      <div class="flex flex-col gap-2">
        <UploadDragger
          :accept="accept"
          :before-upload="beforeUpload"
          :disabled="disabled"
          :multiple="true"
          :show-upload-list="false"
        >
          <div class="flex flex-col items-center gap-1.5 py-5">
            <span
              class="icon-[lucide--cloud-upload] text-primary size-9"
            ></span>
            <span class="text-sm font-medium">{{ draggerTitle }}</span>
            <span v-if="draggerHint" class="text-muted-foreground text-xs">
              {{ draggerHint }}
            </span>
          </div>
        </UploadDragger>
        <slot name="hint"></slot>
      </div>

      <div
        v-if="tasks.length > 0"
        class="border-border bg-muted/20 flex flex-col gap-3 rounded-lg border p-3"
      >
        <div class="flex flex-wrap items-center justify-between gap-2">
          <div class="flex flex-wrap items-center gap-x-3 gap-y-1 text-xs">
            <span class="text-sm font-medium">
              {{ $t('component.uploadQueue.title') }}
            </span>
            <span class="text-muted-foreground">
              {{
                $t('component.uploadQueue.progress', {
                  done: summary.done,
                  total: summary.total,
                })
              }}
            </span>
            <span class="text-emerald-600">
              {{
                $t('component.uploadQueue.succeeded', {
                  count: summary.succeeded,
                })
              }}
            </span>
            <span v-if="summary.failed > 0" class="text-red-500">
              {{
                $t('component.uploadQueue.failed', {
                  count: summary.failed,
                })
              }}
            </span>
          </div>
          <Button
            :disabled="summary.done === 0"
            size="small"
            type="link"
            @click="emit('clear')"
          >
            {{ $t('component.uploadQueue.clearRecords') }}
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
              {{ $t(`component.uploadQueue.${statusMeta[task.status].key}`) }}
            </Tag>
            <div class="flex min-w-0 flex-1 flex-col gap-0.5">
              <div class="flex min-w-0 items-center justify-between gap-2">
                <span class="min-w-0 truncate" :title="task.name">
                  {{ task.name }}
                </span>
                <span class="text-muted-foreground shrink-0">
                  {{ formatFileSize(task.size) }}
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
              @click="emit('retry', task)"
            >
              {{ $t('component.uploadQueue.retry') }}
            </Button>
          </div>
        </div>
      </div>
      <div
        v-else
        class="text-muted-foreground border-border rounded-lg border border-dashed py-4 text-center text-xs"
      >
        {{ $t('component.uploadQueue.empty') }}
      </div>
    </div>

    <template #footer>
      <Button @click="close">
        {{ $t('component.uploadQueue.close') }}
      </Button>
    </template>
  </BasicModal>
</template>
