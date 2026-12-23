<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { createMarkdownDecorator } from '../core/decorator.js';
import { isMermaidFence } from '../core/mermaid/placeholder.js';
import { createChatMarkdown } from '../core/renderer.js';
import { createPaintScheduler } from '../core/scheduler.js';
import {
  findUnclosedFence,
  normalizeStreamingMarkdown,
} from '../core/stream.js';

// Mermaid 图表共享样式：走 JS 引入由 Vite 样式管线处理；`<style src>` 外链写法在
// Vite 8 + plugin-vue 6 下 transformStyle 取不到 descriptor，会直接抛错拖垮整个组件。
import './markdown.css';

const props = withDefaults(
  defineProps<{
    /** 是否允许加载远程图片（默认禁用：只输出 alt 文本与可点击链接）。 */
    allowRemoteImages?: boolean;
    /** 角标可访问名称（index 为 1 基编号）。 */
    citationLabel?: (index: number) => string;
    /** 本轮引用列表；用于把正文 [k] 渲染为可点击角标。 */
    citations?: null | readonly AiChatCitation[];
    /** Markdown 正文。 */
    content: string;
    /** 是否渲染 ```mermaid 图表（默认开启）。 */
    mermaid?: boolean;
    /** 是否仍在流式输出：为 true 时按 rAF + 80ms 节流重渲染。 */
    streaming?: boolean;
  }>(),
  {
    allowRemoteImages: false,
    mermaid: true,
    streaming: false,
    citations: null,
  },
);

const emit = defineEmits<{
  /** 角标点击（index 为 1 基编号 k，与正文 [k] 一致） */
  (event: 'citationClick', index: number): void;
}>();

/** 渲染器按组件实例复用：解析器配置固定，不必每次更新都重建。 */
const renderer = createChatMarkdown({
  allowRemoteImages: props.allowRemoteImages,
  mermaid: props.mermaid,
});

/** 装饰器按组件实例创建：流式整树重写后旧任务由 isStale 丢弃。 */
const decorator = createMarkdownDecorator({
  // citations 是流式补帧数据：用 getter 读取最新值，避免重建装饰器丢掉 Mermaid 状态。
  citationCount: () => props.citations?.length ?? 0,
  citationLabel: (index) => props.citationLabel?.(index),
  mermaid: props.mermaid,
  onCitationClick: (index) => emit('citationClick', index),
});

const root = ref<HTMLElement>();
const html = ref('');

let disposed = false;

const scheduler = createPaintScheduler(paint, 80);

function paint() {
  if (disposed) {
    return;
  }
  html.value = props.content
    ? renderer.render(normalizeStreamingMarkdown(props.content), {
        truncatedFenceLine: resolveTruncatedFenceLine(),
      })
    : '';
  // 即使 html 未变化（如仅 streaming 翻转为 false），也要在 DOM 落地后重跑装饰，
  // 否则"结束帧无内容变化"时 pending 图表永远不会被渲染。
  void nextTick(() => {
    if (!disposed && root.value) {
      decorator.decorate(root.value, { streaming: props.streaming });
    }
  });
}

/** 流式结束后才判定未闭合围栏：流式期间提示"内容不完整"是噪音。 */
function resolveTruncatedFenceLine(): number | undefined {
  if (props.streaming || !props.content) {
    return undefined;
  }
  const unclosed = findUnclosedFence(normalizeStreamingMarkdown(props.content));
  return unclosed && isMermaidFence(unclosed.info) ? unclosed.line : undefined;
}

watch(
  () => [props.content, props.streaming, props.citations?.length] as const,
  ([, streaming]) => {
    if (streaming) {
      scheduler.schedule();
      return;
    }
    // 结束帧立即渲染，避免最后一段内容停在节流队列里
    scheduler.flush();
  },
);

onMounted(paint);

onBeforeUnmount(() => {
  disposed = true;
  scheduler.cancel();
  decorator.dispose();
});
</script>

<template>
  <!-- 渲染结果由 markdown-it 在 html:false + 协议白名单下生成，不接受外部 HTML -->
  <!-- eslint-disable-next-line vue/no-v-html -->
  <div
    ref="root"
    class="mud-markdown"
    :class="[{ 'is-streaming': streaming }]"
    v-html="html"
  ></div>
</template>

<style scoped>
.mud-markdown {
  font-size: var(--mud-font-size-medium, 14px);
  line-height: var(--mud-line-height-relaxed, 1.7);
  color: var(--mud-color-text, #1f2937);
  overflow-wrap: anywhere;
}

.mud-markdown :deep(> :first-child) {
  margin-top: 0;
}

.mud-markdown :deep(> :last-child) {
  margin-bottom: 0;
}

.mud-markdown :deep(p) {
  margin: 0 0 var(--mud-space-2, 8px);
}

.mud-markdown :deep(h1),
.mud-markdown :deep(h2),
.mud-markdown :deep(h3),
.mud-markdown :deep(h4),
.mud-markdown :deep(h5),
.mud-markdown :deep(h6) {
  margin: var(--mud-space-3, 12px) 0 var(--mud-space-1, 4px);
  font-weight: var(--mud-font-weight-semibold, 600);
  line-height: var(--mud-line-height-tight, 1.35);
}

.mud-markdown :deep(h1) {
  font-size: var(--mud-font-size-xl, 18px);
}

.mud-markdown :deep(h2) {
  font-size: var(--mud-font-size-lg, 16px);
}

.mud-markdown :deep(h3),
.mud-markdown :deep(h4),
.mud-markdown :deep(h5),
.mud-markdown :deep(h6) {
  font-size: var(--mud-font-size-medium, 14px);
}

.mud-markdown :deep(ul),
.mud-markdown :deep(ol) {
  padding-left: var(--mud-space-5, 20px);
  margin: 0 0 var(--mud-space-2, 8px);
}

.mud-markdown :deep(ul) {
  list-style-type: disc;
}

.mud-markdown :deep(ol) {
  list-style-type: decimal;
}

.mud-markdown :deep(li ul) {
  list-style-type: circle;
}

.mud-markdown :deep(ol ol) {
  list-style-type: lower-alpha;
}

.mud-markdown :deep(li > ul),
.mud-markdown :deep(li > ol) {
  margin: var(--mud-space-1, 4px) 0 0;
}

.mud-markdown :deep(li) {
  margin: 2px 0;
}

.mud-markdown :deep(a) {
  color: var(--mud-color-primary, #1677ff);
  overflow-wrap: anywhere;
  text-decoration: underline;
}

.mud-markdown :deep(.mud-md-link-unsafe) {
  color: inherit;
  text-decoration: none;
}

.mud-markdown :deep(.mud-md-image) {
  display: inline-flex;
  align-items: center;
  padding: 0 var(--mud-space-1, 4px);
  font-size: var(--mud-font-size-xs, 12px);
  color: var(--mud-color-text-tertiary, #8b95a5);
  text-decoration: none;
  border: 1px dashed var(--mud-color-border, #e5e7eb);
  border-radius: var(--mud-radius-sm, 6px);
}

.mud-markdown :deep(code) {
  padding: 1px 4px;
  font-family: ui-monospace, sfmono-regular, menlo, consolas, monospace;
  font-size: 0.92em;
  color: var(--mud-color-text, #1f2937);
  background: var(--mud-color-surface-sunken, #f7f8fa);
  border-radius: var(--mud-radius-sm, 6px);
}

.mud-markdown :deep(pre) {
  position: relative;
  padding: var(--mud-space-3, 12px);
  margin: 0 0 var(--mud-space-2, 8px);
  overflow-x: auto;
  background: var(--mud-color-surface-sunken, #f7f8fa);
  border-radius: var(--mud-radius-md, 10px);
}

.mud-markdown :deep(pre code) {
  padding: 0;
  font-size: var(--mud-font-size-xs, 12px);
  background: transparent;
}

.mud-markdown :deep(.mud-md-copy) {
  position: absolute;
  top: var(--mud-space-1, 4px);
  right: var(--mud-space-1, 4px);
  padding: 2px var(--mud-space-2, 8px);
  font-size: var(--mud-font-size-xs, 12px);
  line-height: 18px;
  color: var(--mud-color-text-secondary, #4b5563);
  cursor: pointer;
  background: var(--mud-color-surface, #fff);
  border: 1px solid var(--mud-color-border, #e5e7eb);
  border-radius: var(--mud-radius-sm, 6px);
  opacity: 0;
  transition: opacity var(--mud-duration-fast, 120ms) ease;
}

.mud-markdown :deep(pre:hover .mud-md-copy),
.mud-markdown :deep(pre:focus-within .mud-md-copy) {
  opacity: 1;
}

.mud-markdown :deep(.mud-md-cite) {
  color: var(--mud-color-primary, #1677ff);
  background: rgb(22 119 255 / 10%);
}

.mud-markdown :deep(.mud-md-cite:hover),
.mud-markdown :deep(.mud-md-cite:focus-visible) {
  background: rgb(22 119 255 / 20%);
}

.mud-markdown :deep(.mud-md-table-wrap) {
  margin: 0 0 var(--mud-space-2, 8px);
  overflow-x: auto;
}

.mud-markdown :deep(table) {
  width: 100%;
  font-size: var(--mud-font-size-sm, 13px);
  border-collapse: collapse;
}

.mud-markdown :deep(th),
.mud-markdown :deep(td) {
  padding: var(--mud-space-1, 4px) var(--mud-space-2, 8px);
  text-align: left;
  white-space: nowrap;
  border: 1px solid var(--mud-color-border, #e5e7eb);
}

.mud-markdown :deep(th) {
  font-weight: var(--mud-font-weight-semibold, 600);
  background: var(--mud-color-surface-sunken, #f7f8fa);
}

.mud-markdown :deep(blockquote) {
  padding: var(--mud-space-1, 4px) var(--mud-space-3, 12px);
  margin: 0 0 var(--mud-space-2, 8px);
  color: var(--mud-color-text-secondary, #4b5563);
  border-left: 3px solid var(--mud-color-border, #e5e7eb);
}

.mud-markdown :deep(hr) {
  height: 1px;
  margin: var(--mud-space-3, 12px) 0;
  background: var(--mud-color-border, #e5e7eb);
  border: 0;
}

.mud-markdown :deep(.mud-md-truncated) {
  margin: var(--mud-space-2, 8px) 0 0;
  font-size: var(--mud-font-size-xs, 12px);
  color: var(--mud-color-text-tertiary, #8b95a5);
}

@media (hover: none) {
  .mud-markdown :deep(.mud-md-copy) {
    opacity: 1;
  }
}
</style>
