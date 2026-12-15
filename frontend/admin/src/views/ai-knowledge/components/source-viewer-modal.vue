<script setup lang="ts">
/**
 * 原文视图（PRD-20 F5.2 / D10 一期）：分段抽屉「查看原文」与引用定位共用。
 * - txt/md/csv 等文本类：拉全文按 [StartPosition, EndPosition) 高亮；
 * - PDF：pdfjs-dist 渲染并跳转到 chunk.Page（一期不做页内区间高亮）；
 * - docx/xlsx：@vue-office 预览；其余格式提示下载查看。
 */
import type { ID } from '@/api/common';

import type { HighlightSegment } from '../utils/source-view';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import { aiKnowledgeDownload } from '@/api/ai/knowledge';
import { downloadFileFromBlob } from '@/utils/download';
import { useI18n } from '@mud/ui/locales';
import { useVbenModal } from '@mud/ui/popup';
import VueOfficeDocx from '@vue-office/docx';
import VueOfficeExcel from '@vue-office/excel';
import { Alert, Button, Empty, message, Spin, Tag } from 'antdv-next';

import {
  buildHighlightSegments,
  isTextLikeFile,
  resolvePdfPageNumber,
} from '../utils/source-view';
import PdfPageViewer from './pdf-page-viewer.vue';

import '@vue-office/docx/lib/v3/index.css';
import '@vue-office/excel/lib/v3/index.css';

/** 引用/分段定位信息：绝对字符区间 + 页码（均为可选，缺失时只展示不定位） */
export interface SourceChunkFocus {
  endPosition?: null | number;
  page?: null | number;
  startPosition?: null | number;
  /** 页内纵坐标（pt，左上原点 y 向下）；PDF 定位查看器按此画框 */
  top?: null | number;
  /** 页内横坐标（pt） */
  left?: null | number;
}

defineOptions({ name: 'AiKnowledgeSourceViewerModal' });
const props = defineProps<{
  documentId?: ID | null;
  fileName?: string;
  focus?: null | SourceChunkFocus;
  knowledgeId: ID;
  open: boolean;
}>();
const emit = defineEmits<{ 'update:open': [value: boolean] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const [BasicModal, modalApi] = useVbenModal({
  footer: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      emit('update:open', false);
    }
  },
  width: 960,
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

type ViewerKind = 'docx' | 'loading' | 'pdf' | 'text' | 'unsupported' | 'xlsx';

const kind = ref<ViewerKind>('loading');
const loading = ref(false);
const error = ref('');
const textSegments = ref<HighlightSegment[]>([]);
const previewUrl = ref('');
const pdfFailed = ref(false);
const totalPages = ref(0);
const currentPage = ref(1);
const downloading = ref(false);

const extension = computed(() => {
  const name = props.fileName ?? '';
  const index = name.lastIndexOf('.');
  return index < 0 ? '' : name.slice(index + 1).toLowerCase();
});

const title = computed(() =>
  props.fileName
    ? t('pages.ai.knowledge.sourceViewTitle', { name: props.fileName })
    : t('pages.ai.knowledge.sourceViewTitlePlain'),
);

const pageHint = computed(() => {
  if (!props.focus?.page) {
    return '';
  }
  return t('pages.ai.knowledge.sourceViewPageHint', {
    page: props.focus.page,
  });
});

/** 仅在目标页存在且坐标有效时下发定位点；非目标页不画框 */
const pdfFocusPoint = computed(() => {
  const { left, page, top } = props.focus ?? {};
  if (
    !page ||
    page !== currentPage.value ||
    typeof top !== 'number' ||
    typeof left !== 'number' ||
    !Number.isFinite(top) ||
    !Number.isFinite(left)
  ) {
    return null;
  }
  return { left, top };
});

function reset() {
  kind.value = 'loading';
  error.value = '';
  textSegments.value = [];
  pdfFailed.value = false;
  totalPages.value = 0;
  currentPage.value = 1;
  revokePreviewUrl();
}

function revokePreviewUrl() {
  if (previewUrl.value) {
    URL.revokeObjectURL(previewUrl.value);
    previewUrl.value = '';
  }
}

async function load() {
  if (!props.documentId) {
    kind.value = 'unsupported';
    return;
  }
  reset();
  loading.value = true;
  try {
    const blob = await aiKnowledgeDownload(props.knowledgeId, props.documentId);
    const ext = extension.value;
    if (isTextLikeFile(props.fileName ?? '')) {
      const text = await blob.text();
      textSegments.value = buildHighlightSegments(
        text,
        props.focus?.startPosition,
        props.focus?.endPosition,
      );
      kind.value = 'text';
      return;
    }
    if (ext === 'pdf' || ext === 'docx' || ext === 'xlsx') {
      previewUrl.value = URL.createObjectURL(blob);
      kind.value = ext;
      if (ext === 'pdf') {
        currentPage.value = resolvePdfPageNumber(props.focus?.page) ?? 1;
      }
      return;
    }
    kind.value = 'unsupported';
  } catch (caught) {
    error.value =
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.sourceViewLoadFailed');
  } finally {
    loading.value = false;
  }
}

async function handleDownload() {
  if (!props.documentId) {
    return;
  }
  downloading.value = true;
  try {
    const blob = await aiKnowledgeDownload(props.knowledgeId, props.documentId);
    downloadFileFromBlob({
      fileName: props.fileName,
      source: blob,
    });
  } catch (caught) {
    message.error(
      caught instanceof Error
        ? caught.message
        : t('pages.ai.knowledge.downloadFailed'),
    );
  } finally {
    downloading.value = false;
  }
}

function handlePdfReady(pages: number) {
  pdfFailed.value = false;
  totalPages.value = pages;
}

function turnPage(delta: number) {
  const next = currentPage.value + delta;
  if (next < 1 || (totalPages.value > 0 && next > totalPages.value)) {
    return;
  }
  currentPage.value = next;
}

watch(
  () => [props.open, props.documentId, props.fileName],
  ([open]) => {
    if (!open) {
      reset();
      return;
    }
    void load();
  },
  { immediate: true },
);

onBeforeUnmount(revokePreviewUrl);
</script>

<template>
  <BasicModal :title="title">
    <div class="mb-3 flex flex-wrap items-center gap-2">
      <Tag v-if="focus?.startPosition != null" color="blue">
        {{
          t('pages.ai.knowledge.sourceViewRangeHint', {
            end: focus.endPosition ?? '-',
            start: focus.startPosition,
          })
        }}
      </Tag>
      <span v-if="pageHint" class="text-muted-foreground text-xs">
        {{ pageHint }}
      </span>
      <div class="flex-1" />
      <Button :loading="downloading" size="small" @click="handleDownload">
        {{ t('pages.ai.knowledge.sourceViewDownload') }}
      </Button>
    </div>

    <Alert v-if="error" class="mb-3" :message="error" type="error" show-icon />

    <Spin :spinning="loading">
      <!-- 文本类：区间高亮 -->
      <div
        v-if="kind === 'text'"
        class="max-h-[62vh] overflow-auto rounded-md border p-4 text-sm leading-7 whitespace-pre-wrap"
      >
        <template v-for="(segment, index) in textSegments" :key="index">
          <mark
            v-if="segment.highlight"
            class="bg-amber-200 text-inherit dark:bg-amber-500/40 dark:text-amber-50"
            >{{ segment.text }}</mark
          >
          <template v-else>{{ segment.text }}</template>
        </template>
      </div>

      <!-- PDF：跳页渲染 -->
      <div v-else-if="kind === 'pdf'" class="max-h-[62vh] overflow-auto">
        <Alert
          v-if="pdfFailed"
          class="mb-3"
          :message="t('pages.ai.knowledge.sourceViewPdfFailed')"
          type="error"
          show-icon
        />
        <PdfPageViewer
          v-else
          :focus-point="pdfFocusPoint"
          :page-number="currentPage"
          :src="previewUrl"
          @failed="pdfFailed = true"
          @ready="handlePdfReady"
        />
        <div
          v-if="!pdfFailed"
          class="mt-3 flex items-center justify-center gap-3 text-xs"
        >
          <Button
            size="small"
            :disabled="currentPage <= 1"
            @click="turnPage(-1)"
          >
            {{ t('pages.ai.knowledge.sourceViewPrevPage') }}
          </Button>
          <span class="text-muted-foreground">
            {{
              t('pages.ai.knowledge.sourceViewPageIndicator', {
                current: currentPage,
                total: totalPages || '-',
              })
            }}
          </span>
          <Button
            size="small"
            :disabled="totalPages > 0 && currentPage >= totalPages"
            @click="turnPage(1)"
          >
            {{ t('pages.ai.knowledge.sourceViewNextPage') }}
          </Button>
        </div>
      </div>

      <!-- docx / xlsx：office 预览 -->
      <div
        v-else-if="kind === 'docx' || kind === 'xlsx'"
        class="h-[62vh] overflow-auto rounded-md border"
      >
        <VueOfficeDocx v-if="kind === 'docx'" :src="previewUrl" />
        <VueOfficeExcel
          v-else
          :options="{ showContextmenu: false }"
          :src="previewUrl"
        />
      </div>

      <Empty
        v-else-if="kind === 'unsupported'"
        :description="t('pages.ai.knowledge.sourceViewUnsupported')"
      />
    </Spin>
  </BasicModal>
</template>
