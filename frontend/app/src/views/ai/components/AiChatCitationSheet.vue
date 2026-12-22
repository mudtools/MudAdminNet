<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';
import type { HighlightSegment } from '@mud/core/ai';

import { computed, ref, watch } from 'vue';

import { Icon } from '@/adapters/mobile-ui';
import MudSheet from '@/components/MudSheet.vue';
import { $t as t } from '@/locales';
import {
  buildHighlightSegments,
  buildTextRangeSegments,
  formatCitationLocation,
  formatCitationScore,
  isTextLikeFileName,
} from '@mud/core/ai';

const props = defineProps<{
  canReadKnowledge: boolean;
  citation?: AiChatCitation | null;
  /** 读取当前引用原文二进制；缺省时不提供打开原文入口 */
  loadBlob?: ((citation: AiChatCitation) => Promise<Blob>) | null;
  modelValue: boolean;
}>();

const emit = defineEmits<{
  copy: [];
  openSource: [];
  'update:modelValue': [value: boolean];
}>();

/** 来源信息：文档编码缺失时不占位（FR-4.1） */
const metaText = computed(() => {
  const citation = props.citation;
  if (!citation) {
    return '';
  }
  const base = t('pages.app.ai.citation.meta', {
    chunk: citation.chunkNo,
    file: citation.fileName,
    knowledge: citation.knowledgeName,
  });
  return citation.documentCode ? `${citation.documentCode} · ${base}` : base;
});

const scoreText = computed(() => formatCitationScore(props.citation?.score));
const locationText = computed(() =>
  props.citation ? formatCitationLocation(props.citation) : '',
);

/** 片段高亮：命中区间由后端给出，这里只按区间切段渲染 */
const snippetSegments = computed<HighlightSegment[]>(() => {
  const citation = props.citation;
  if (!citation) return [];
  return buildHighlightSegments(citation.snippet, citation.highlightRanges);
});

/** 文本类原文可在抽屉内联预览；PDF / Office 等交给系统下载 */
const isTextLike = computed(() =>
  isTextLikeFileName(props.citation?.fileName ?? ''),
);

const sourceOpen = ref(false);
const sourceBusy = ref(false);
const sourceFailed = ref(false);
const sourceText = ref('');

/** 全文预览按引用在原文中的绝对字符区间定位高亮 */
const sourceSegments = computed<HighlightSegment[]>(() => {
  const citation = props.citation;
  if (!citation) return [];
  return buildTextRangeSegments(
    sourceText.value,
    citation.startPosition,
    citation.endPosition,
  );
});

// 切换引用或关闭弹层时清空上一次的原文预览，避免内容串档
watch(
  () => [props.modelValue, props.citation?.chunkId],
  () => {
    sourceOpen.value = false;
    sourceBusy.value = false;
    sourceFailed.value = false;
    sourceText.value = '';
  },
);

async function handleOpenFile() {
  const citation = props.citation;
  const loadBlob = props.loadBlob;
  if (!citation || !loadBlob || sourceBusy.value) return;
  // 文本类已加载过：再次点击只在展开 / 收起之间切换
  if (isTextLike.value && sourceText.value) {
    sourceOpen.value = !sourceOpen.value;
    return;
  }
  sourceBusy.value = true;
  sourceFailed.value = false;
  try {
    const blob = await loadBlob(citation);
    if (isTextLike.value) {
      sourceText.value = await blob.text();
      sourceOpen.value = true;
      return;
    }
    triggerDownload(blob, citation.fileName);
  } catch {
    sourceFailed.value = true;
  } finally {
    sourceBusy.value = false;
  }
}

/** 非文本格式不做内嵌解析，直接触发系统下载，失败提示重试 */
function triggerDownload(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const link = window.document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
}
</script>

<template>
  <MudSheet
    :model-value="modelValue"
    :title="t('pages.app.ai.citation.title')"
    @update:model-value="emit('update:modelValue', $event)"
  >
    <div v-if="citation" class="ai-citation-detail">
      <p class="ai-citation-detail__meta">{{ metaText }}</p>
      <p class="ai-citation-detail__snippet">
        <template v-for="(segment, index) in snippetSegments" :key="index">
          <mark v-if="segment.highlight" class="ai-citation-detail__mark">{{
            segment.text
          }}</mark>
          <template v-else>{{ segment.text }}</template>
        </template>
      </p>
      <div class="ai-citation-detail__info">
        <span>{{ t('pages.app.ai.citation.score') }} {{ scoreText }}</span>
        <span v-if="locationText">{{ locationText }}</span>
      </div>
      <section
        v-if="sourceOpen && sourceText"
        class="ai-citation-detail__source"
      >
        <p class="ai-citation-detail__source-title">
          {{ t('pages.app.ai.citation.sourcePreview') }}
        </p>
        <p class="ai-citation-detail__source-text">
          <template v-for="(segment, index) in sourceSegments" :key="index">
            <mark v-if="segment.highlight" class="ai-citation-detail__mark">{{
              segment.text
            }}</mark>
            <template v-else>{{ segment.text }}</template>
          </template>
        </p>
      </section>
      <p v-if="sourceFailed" class="ai-citation-detail__error">
        {{ t('pages.app.ai.citation.sourceFailed') }}
      </p>
      <div class="ai-citation-detail__actions">
        <button
          v-if="canReadKnowledge && loadBlob"
          class="ai-citation-detail__copy"
          :disabled="sourceBusy"
          type="button"
          @click="handleOpenFile"
        >
          <Icon name="notes-o" size="16" />
          {{ t('pages.app.ai.citation.openFile') }}
        </button>
        <button
          v-if="canReadKnowledge"
          class="ai-citation-detail__copy"
          type="button"
          @click="emit('openSource')"
        >
          <Icon name="link-o" size="16" />
          {{ t('pages.app.ai.citation.openSource') }}
        </button>
        <button
          class="ai-citation-detail__copy"
          type="button"
          @click="emit('copy')"
        >
          <Icon name="description" size="16" />
          {{ t('pages.app.ai.citation.copySnippet') }}
        </button>
      </div>
    </div>
  </MudSheet>
</template>
