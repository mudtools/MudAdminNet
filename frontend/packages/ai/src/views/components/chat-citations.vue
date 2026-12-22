<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { computed, nextTick, onBeforeUnmount, ref } from 'vue';

import {
  CheckOutlined,
  CopyOutlined,
  EyeOutlined,
  FileSearchOutlined,
  FileTextOutlined,
} from '@antdv-next/icons';
import { formatCitationScore } from '@mud/core/ai';

import { copyText } from '../clipboard';
import HighlightedSnippet from './highlighted-snippet.vue';

interface CitationEntry {
  citation: AiChatCitation;
  /** 与正文角标一致的 1 基引用编号 */
  index: number;
  key: string;
}

interface CitationGroup {
  documentCode?: null | string;
  entries: CitationEntry[];
  fileName: string;
  key: string;
  knowledgeName: string;
}

/** 折叠态默认展示的来源条数 */
const DEFAULT_VISIBLE = 3;

const props = defineProps<{
  citations: AiChatCitation[];
}>();

const emit = defineEmits<{
  locate: [index: number];
  open: [citation: AiChatCitation];
}>();

const expanded = ref(false);
const copiedKey = ref<null | string>(null);
const flashIndex = ref<null | number>(null);
const listRef = ref<HTMLElement>();
let copyTimer: number | undefined;
let flashTimer: number | undefined;

/** 空片段已由后端过滤（前端兜底）；保留原始下标保证编号与正文 [k] 对齐 */
const entries = computed<CitationEntry[]>(() =>
  props.citations
    .map((citation, position) => ({
      key: `${citation.knowledgeId}-${citation.documentId}-${citation.chunkId}`,
      index: position + 1,
      citation,
    }))
    .filter((entry) => entry.citation.snippet.trim().length > 0),
);

const documentCount = computed(
  () =>
    new Set(
      entries.value.map(
        (entry) =>
          `${entry.citation.knowledgeId}-${entry.citation.documentId}`,
      ),
    ).size,
);

const visibleEntries = computed(() =>
  expanded.value ? entries.value : entries.value.slice(0, DEFAULT_VISIBLE),
);

/** 同文档多片段归并到同一卡片，组与组之间按首次引用顺序排列 */
const groups = computed<CitationGroup[]>(() => {
  const map = new Map<string, CitationGroup>();
  for (const entry of visibleEntries.value) {
    const { citation } = entry;
    const key = `${citation.knowledgeId}-${citation.documentId}`;
    let group = map.get(key);
    if (!group) {
      group = {
        key,
        entries: [],
        fileName: citation.fileName,
        documentCode: citation.documentCode,
        knowledgeName: citation.knowledgeName,
      };
      map.set(key, group);
    }
    group.entries.push(entry);
  }
  return [...map.values()];
});

const hasMore = computed(() => entries.value.length > DEFAULT_VISIBLE);

function relevanceOf(score: number) {
  if (score >= 0.6) {
    return {
      class: 'text-emerald-600 dark:text-emerald-400',
      label: '相关度高',
    };
  }
  if (score >= 0.3) {
    return { class: 'text-amber-600 dark:text-amber-400', label: '相关度中' };
  }
  return { class: 'text-muted-foreground', label: '相关度低' };
}

function isCopied(entry: CitationEntry) {
  return copiedKey.value === entry.key;
}

async function copySnippet(entry: CitationEntry) {
  try {
    await copyText(entry.citation.snippet);
    copiedKey.value = entry.key;
  } catch {
    copiedKey.value = null;
    return;
  }
  if (copyTimer !== undefined) {
    window.clearTimeout(copyTimer);
  }
  copyTimer = window.setTimeout(() => {
    copyTimer = undefined;
    copiedKey.value = null;
  }, 1500);
}

function flashEntry(index: number) {
  if (flashTimer !== undefined) {
    window.clearTimeout(flashTimer);
  }
  flashIndex.value = index;
  flashTimer = window.setTimeout(() => {
    flashTimer = undefined;
    flashIndex.value = null;
  }, 1600);
}

/** 正文角标点击后滚动定位到对应来源片段并短暂高亮 */
async function focusCitation(index: number) {
  if (!entries.value.some((entry) => entry.index === index)) {
    return;
  }
  if (!expanded.value && index > DEFAULT_VISIBLE) {
    expanded.value = true;
  }
  await nextTick();
  const target = listRef.value?.querySelector<HTMLElement>(
    `[data-citation-index="${index}"]`,
  );
  if (!target) {
    return;
  }
  target.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
  flashEntry(index);
}

defineExpose({ focusCitation });

onBeforeUnmount(() => {
  if (copyTimer !== undefined) {
    window.clearTimeout(copyTimer);
  }
  if (flashTimer !== undefined) {
    window.clearTimeout(flashTimer);
  }
});
</script>

<template>
  <div v-if="entries.length" class="mt-3 w-full">
    <div class="text-muted-foreground mb-1.5 flex items-center gap-2 text-xs">
      <span class="flex items-center gap-1">
        <FileSearchOutlined />
        <span>
          引用来源 · {{ entries.length }} 处
          <template v-if="documentCount > 1">
            · {{ documentCount }} 篇文档
          </template>
        </span>
      </span>
      <button
        v-if="hasMore"
        class="text-primary ml-auto cursor-pointer hover:underline"
        type="button"
        @click="expanded = !expanded"
      >
        {{ expanded ? '收起' : `展开全部 ${entries.length} 处` }}
      </button>
    </div>
    <div ref="listRef" class="flex flex-col gap-2">
      <section
        v-for="group in groups"
        :key="group.key"
        class="bg-muted/40 rounded-lg p-1.5"
      >
        <header
          class="flex min-w-0 items-center gap-1.5 px-1 pb-1 text-xs"
          :title="
            group.documentCode
              ? `${group.documentCode} · ${group.fileName}`
              : group.fileName
          "
        >
          <FileTextOutlined class="text-muted-foreground shrink-0" />
          <span class="truncate font-medium">{{ group.fileName }}</span>
          <span
            class="bg-primary/10 text-primary ml-auto shrink-0 rounded px-1.5 py-0.5 text-[11px]"
          >
            {{ group.knowledgeName }}
          </span>
        </header>
        <div class="grid gap-1 sm:grid-cols-2">
          <div
            v-for="entry in group.entries"
            :key="entry.key"
            class="hover:bg-background/70 min-w-0 rounded-md px-1.5 py-1.5 transition-colors"
            :class="flashIndex === entry.index ? 'bg-primary/15' : ''"
            :data-citation-index="entry.index"
          >
            <div class="flex items-center gap-1.5 text-xs">
              <button
                class="bg-primary/10 text-primary hover:bg-primary/20 shrink-0 cursor-pointer rounded px-1 font-mono text-[11px]"
                type="button"
                :title="`定位到正文引用 [${entry.index}]`"
                @click="emit('locate', entry.index)"
              >
                [{{ entry.index }}]
              </button>
              <span class="text-muted-foreground shrink-0">
                片段 {{ entry.citation.chunkNo }}
              </span>
              <span
                class="shrink-0"
                :class="relevanceOf(entry.citation.score).class"
                :title="`原始相关度 ${formatCitationScore(entry.citation.score)}（检索匹配度，不代表答案正确性）`"
              >
                {{ relevanceOf(entry.citation.score).label }}
              </span>
              <span class="ml-auto flex shrink-0 items-center gap-0.5">
                <button
                  class="text-muted-foreground hover:text-primary cursor-pointer rounded p-0.5"
                  type="button"
                  :aria-label="isCopied(entry) ? '已复制' : '复制片段'"
                  :title="isCopied(entry) ? '已复制' : '复制片段'"
                  @click="copySnippet(entry)"
                >
                  <CheckOutlined v-if="isCopied(entry)" />
                  <CopyOutlined v-else />
                </button>
                <button
                  class="text-muted-foreground hover:text-primary cursor-pointer rounded p-0.5"
                  type="button"
                  aria-label="查看详情"
                  title="查看详情"
                  @click="emit('open', entry.citation)"
                >
                  <EyeOutlined />
                </button>
              </span>
            </div>
            <button
              class="mt-1 block w-full cursor-pointer text-left text-xs"
              type="button"
              :title="entry.citation.snippet"
              @click="emit('open', entry.citation)"
            >
              <span class="line-clamp-2 break-words whitespace-normal">
                <HighlightedSnippet
                  :ranges="entry.citation.highlightRanges"
                  :text="entry.citation.snippet"
                />
              </span>
            </button>
          </div>
        </div>
      </section>
    </div>
  </div>
</template>
