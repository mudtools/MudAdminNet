<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { computed, ref, watch } from 'vue';

import { formatCitationLocation, formatCitationScore } from '@mud/core/ai';
import { IconifyIcon } from '@mud/ui/icons';
import { useVbenModal } from '@mud/ui/popup';
import { Alert, Button, message } from 'antdv-next';

import { useAiViewContext } from '../provider';
import CitationSourceViewer from './citation-source-viewer.vue';
import HighlightedSnippet from './highlighted-snippet.vue';

const props = defineProps<{
  citation?: AiChatCitation | null;
  open: boolean;
}>();
const emit = defineEmits<{
  'update:open': [value: boolean];
}>();

/**
 * 系统标准弹窗（BasicModal）：查看/下载等动作按钮统一进底部按钮行
 * （prepend-footer，位于取消/确定左侧）；纯信息弹窗无确认动作，两个默认
 * 按钮都只负责关闭。
 */
const [BasicModal, modalApi] = useVbenModal({
  showCancelButton: true,
  showConfirmButton: true,
  onConfirm() {
    emit('update:open', false);
  },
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

const context = useAiViewContext();
/** 平台未注入下载实现（如业务端只读引用）时不展示下载入口 */
const canRead = computed(
  () => Boolean(context.downloadCitation) && context.canDownloadCitation(),
);
/** 平台注入知识库路由能力时展示「查看知识库」入口 */
const canOpenSource = computed(() => Boolean(context.openCitationSource));
/** 平台注入原文读取能力时展示「查看原文」入口（无读权限不注入） */
const canViewSource = computed(() => Boolean(context.loadCitationBlob));

/** 原文定位信息（页码 / 绝对字符区间 / heading），缺字段自动省略 */
const locationText = computed(() =>
  props.citation ? formatCitationLocation(props.citation) : '',
);
const scoreText = computed(() => formatCitationScore(props.citation?.score));
const downloading = ref(false);
const viewerOpen = ref(false);

function handleOpenSource() {
  if (!props.citation || !context.openCitationSource) {
    return;
  }
  context.openCitationSource(props.citation);
  emit('update:open', false);
}

function handleViewSource() {
  // 先关详情再开查看器，避免双层弹窗的 Esc/关闭语义歧义
  viewerOpen.value = true;
  emit('update:open', false);
}

function viewLoadBlob(): Promise<Blob> {
  const loader = context.loadCitationBlob;
  if (!loader || !props.citation) {
    return Promise.reject(new Error('未注入原文读取能力'));
  }
  return loader(props.citation);
}

/** 查看器下载复用平台实现；无下载能力时不出入口 */
function viewDownload(): Promise<void> {
  const download = context.downloadCitation;
  if (!download || !props.citation) {
    return Promise.resolve();
  }
  return download(props.citation);
}

async function handleDownload() {
  if (!props.citation || !canRead.value || !context.downloadCitation) {
    return;
  }
  downloading.value = true;
  try {
    await context.downloadCitation(props.citation);
  } catch (caught) {
    message.error(caught instanceof Error ? caught.message : '原文下载失败');
  } finally {
    downloading.value = false;
  }
}
</script>

<template>
  <div>
    <BasicModal :width="880" title="引用详情">
      <template v-if="citation">
        <div class="citation-dialog">
          <div class="text-sm leading-6">
            <div
              class="flex min-w-0 flex-wrap items-baseline gap-x-3 gap-y-0.5"
            >
              <span class="shrink-0">
                <IconifyIcon
                  class="text-muted-foreground mr-1 inline-block size-3.5 align-[-2px]"
                  icon="lucide:library"
                />
                <span class="text-muted-foreground">知识库：</span
                >{{ citation.knowledgeName }}
              </span>
              <span class="min-w-0 flex-1 truncate" :title="citation.fileName">
                <IconifyIcon
                  class="text-muted-foreground mr-1 inline-block size-3.5 align-[-2px]"
                  icon="lucide:file-text"
                />
                <span class="text-muted-foreground">文件：</span>
                <span v-if="citation.documentCode" class="font-mono">{{
                  citation.documentCode
                }}</span>
                <span v-if="citation.documentCode"> · </span
                >{{ citation.fileName }}
              </span>
            </div>
            <div
              class="text-muted-foreground mt-0.5 flex flex-wrap items-baseline gap-x-3 gap-y-0.5 text-xs"
            >
              <span>
                <IconifyIcon
                  class="mr-1 inline-block size-3 align-[-2px]"
                  icon="lucide:layers"
                />
                第 {{ citation.chunkNo }} 段 · 原始相关度 {{ scoreText }}
              </span>
              <span v-if="locationText">
                <IconifyIcon
                  class="mr-1 inline-block size-3 align-[-2px]"
                  icon="lucide:map-pin"
                />
                {{ locationText }}
              </span>
            </div>
          </div>
          <div
            class="citation-snippet bg-muted mt-3 max-h-[320px] overflow-auto rounded-md p-3 text-sm leading-6 whitespace-pre-wrap"
          >
            <HighlightedSnippet
              :ranges="citation.highlightRanges"
              :text="citation.snippet"
            />
          </div>
          <Alert
            v-if="!canRead"
            class="mt-3"
            message="你当前没有知识原文读取权限，仅可查看已脱敏的引用片段。"
            type="info"
            show-icon
          />
        </div>
      </template>
      <template #prepend-footer>
        <Button v-if="canViewSource" @click="handleViewSource">
          查看原文
        </Button>
        <Button v-if="canOpenSource" @click="handleOpenSource">
          查看知识库
        </Button>
        <Button v-if="canRead" :loading="downloading" @click="handleDownload">
          下载原文
        </Button>
      </template>
    </BasicModal>
    <CitationSourceViewer
      v-if="viewerOpen && citation"
      :download="context.downloadCitation ? viewDownload : undefined"
      :file-name="citation.fileName"
      :focus="citation"
      :load-blob="viewLoadBlob"
      :open="viewerOpen"
      @update:open="viewerOpen = $event"
    />
  </div>
</template>

<style>
/*
 * 最大化时预览区自适应视口剩余高度：内容改纵向 flex、片段区吃满剩余空间。
 * 仅在弹窗全屏态生效；常规尺寸保持块级布局与 max-h-320 内滚，行为不变。
 */
.vben-modal.vben-modal-fullscreen .citation-dialog {
  display: flex;
  flex-direction: column;
  height: 100%;
}

.vben-modal.vben-modal-fullscreen .citation-dialog .citation-snippet {
  flex: 1 1 auto;
  min-height: 0;
  max-height: none;
}
</style>
