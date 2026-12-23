<script setup lang="ts">
/*
 * 渲染结果由 @mud/markdown 在 html:false + 协议白名单下生成，不接受外部 HTML。
 * 模板须保持单根（外层包裹 <transition>），故 v-html 的 eslint 禁用放在此处的文件级作用域。
 */
/* eslint-disable vue/no-v-html */
import type { AiChatCitation } from '@mud/contracts/ai';

import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { resolveCitation } from '@mud/core/ai';
import {
  createChatMarkdown,
  createMarkdownDecorator,
  createPaintScheduler,
  findUnclosedFence,
  isMermaidFence,
  normalizeStreamingMarkdown,
} from '@mud/markdown';
import Prism from 'prismjs';

import { copyText } from '../clipboard';
import CitationHoverCard from './citation-hover-card.vue';

import 'prismjs/components/prism-bash';
import 'prismjs/components/prism-csharp';
import 'prismjs/components/prism-java';
import 'prismjs/components/prism-json';
import 'prismjs/components/prism-python';
import 'prismjs/components/prism-sql';
import 'prismjs/components/prism-typescript';
import 'prismjs/components/prism-yaml';

import '@mud/markdown/style.css';

/**
 * PC / 业务端对话 Markdown（PRD-08 §4.6 阶段二，PRD-15 完成装饰管线统一）：
 * 解析、安全策略、表格包裹、复制、Mermaid 调度统一由 `@mud/markdown` 提供，
 * 本组件只保留 PC 侧的 Prism 语法高亮与字号/配色覆盖。
 *
 * 引用角标：`[k]` 由装饰器渲染为 `.mud-md-cite`，本组件用事件委托接管
 * 点击（上抛 citationClick）与悬浮/聚焦（本地弹悬浮卡），不再逐节点绑定。
 */
const props = defineProps<{
  /** 本轮引用列表；正文 [k] 据此渲染为角标并参与悬浮卡预览 */
  citations?: null | readonly AiChatCitation[];
  content: string;
  /** 是否渲染 Mermaid 图表（思考区传 false，按普通代码块输出） */
  mermaid?: boolean;
  /** 流式中：解析与高亮都节流到 80ms，结束后立即补一次 */
  streaming?: boolean;
}>();

const emit = defineEmits<{
  /** 角标点击（index 为 1 基编号 k，与正文 [k] 一致） */
  (event: 'citationClick', index: number): void;
  /** 悬浮卡「查看详情」（index 为 1 基编号 k） */
  (event: 'citationDetail', index: number): void;
}>();

/** 角标选择器：与 @mud/markdown 装饰器输出的 class 保持一致 */
const CITE_SELECTOR = '.mud-md-cite';
/** 悬浮卡根节点选择器：焦点落入卡片内时不收起 */
const HOVER_CARD_SELECTOR = '.citation-hover-card';
/** 移出角标后的宽限期，覆盖移向卡片时的空隙与路径 */
const HIDE_DELAY_MS = 180;

const renderer = createChatMarkdown({ mermaid: props.mermaid ?? true });
const container = ref<HTMLElement>();
const html = ref('');

interface HoverState {
  citation: AiChatCitation;
  /** 1 基引用编号，与正文 [k] 一致 */
  index: number;
  rect: { bottom: number; left: number; top: number };
}

const hover = ref<HoverState | null>(null);

const decorator = createMarkdownDecorator({
  copyText,
  // citations 是流式补帧数据：用 getter 读取最新值，避免重建装饰器丢掉 Mermaid 状态。
  citationCount: () => props.citations?.length ?? 0,
  // aria-label 带出编号与文件名（FR-9.1）；文件名缺失时只保留编号。
  citationLabel: (index) => {
    const citation = resolveCitation(props.citations ?? [], index);
    return citation?.fileName
      ? `引用 ${index} · ${citation.fileName}`
      : `引用 ${index}`;
  },
  mermaid: props.mermaid ?? true,
  onCitationClick: (index) => emit('citationClick', index),
  highlight: (code, language) => {
    if (language && Prism.languages[language]) {
      Prism.highlightElement(code);
    }
  },
});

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
  // html 未变化时（仅 streaming 翻转为 false）也要重跑装饰，否则 pending 图表不会渲染
  void nextTick(() => {
    if (!disposed && container.value) {
      decorator.decorate(container.value, { streaming: props.streaming });
    }
  });
}

/** 流式结束后才判定未闭合围栏。 */
function resolveTruncatedFenceLine(): number | undefined {
  if (props.streaming || !props.content) {
    return undefined;
  }
  const unclosed = findUnclosedFence(normalizeStreamingMarkdown(props.content));
  return unclosed && isMermaidFence(unclosed.info) ? unclosed.line : undefined;
}

let hideTimer: number | undefined;

function cancelHide() {
  if (hideTimer !== undefined) {
    window.clearTimeout(hideTimer);
    hideTimer = undefined;
  }
}

/** 延迟收起：给指针从角标移到悬浮卡预留宽限期 */
function scheduleHide() {
  cancelHide();
  hideTimer = window.setTimeout(() => {
    hideTimer = undefined;
    hideHover();
  }, HIDE_DELAY_MS);
}

function hideHover() {
  cancelHide();
  hover.value = null;
}

function resolveHoverTarget(event: Event): HTMLElement | null {
  const target = event.target;
  if (!(target instanceof Element)) {
    return null;
  }
  const el = target.closest(CITE_SELECTOR);
  if (!(el instanceof HTMLElement) || !container.value?.contains(el)) {
    return null;
  }
  return el;
}

function showHover(el: HTMLElement) {
  const raw = Number(el.dataset.citeIndex);
  const citation = resolveCitation(props.citations ?? [], raw);
  if (!citation) {
    hideHover();
    return;
  }
  const rect = el.getBoundingClientRect();
  hover.value = {
    citation,
    index: raw,
    rect: { bottom: rect.bottom, left: rect.left, top: rect.top },
  };
}

function handleMouseOver(event: MouseEvent) {
  const el = resolveHoverTarget(event);
  if (!el) {
    scheduleHide();
    return;
  }
  cancelHide();
  showHover(el);
}

function handleFocusIn(event: FocusEvent) {
  const el = resolveHoverTarget(event);
  if (el) {
    cancelHide();
    showHover(el);
  }
}

/** 焦点仍在角标或悬浮卡内（连续 Tab / 点「查看详情」）时不收起 */
function handleFocusOut(event: FocusEvent) {
  const next =
    event.relatedTarget instanceof Element
      ? event.relatedTarget.closest(`${CITE_SELECTOR}, ${HOVER_CARD_SELECTOR}`)
      : null;
  if (!next) {
    hideHover();
  }
}

function handleKeyDown(event: KeyboardEvent) {
  if (event.key === 'Escape') {
    hideHover();
  }
}

function handleDetail() {
  const current = hover.value;
  if (!current) {
    return;
  }
  hideHover();
  emit('citationDetail', current.index);
}

watch(
  () => [props.content, props.streaming, props.citations?.length] as const,
  ([, streaming]) => {
    if (streaming) {
      scheduler.schedule();
      return;
    }
    // 结束帧立即渲染：避免最后一段内容停在节流队列里
    scheduler.flush();
  },
);

onMounted(() => {
  paint();
  window.addEventListener('keydown', handleKeyDown);
});

onBeforeUnmount(() => {
  disposed = true;
  cancelHide();
  scheduler.cancel();
  decorator.dispose();
  window.removeEventListener('keydown', handleKeyDown);
});
</script>

<template>
  <div>
    <div
      ref="container"
      class="chat-markdown min-w-0"
      @focusin="handleFocusIn"
      @focusout="handleFocusOut"
      @mouseleave="scheduleHide"
      @mouseover="handleMouseOver"
      v-html="html"
    ></div>
    <CitationHoverCard
      v-if="hover"
      :citation="hover.citation"
      :rect="hover.rect"
      @detail="handleDetail"
      @focusin="cancelHide"
      @mouseenter="cancelHide"
      @mouseleave="scheduleHide"
    />
  </div>
</template>

<style scoped>
.chat-markdown {
  font-size: 14px;
  line-height: 1.7;
  color: hsl(var(--foreground));
  overflow-wrap: anywhere;
}

.chat-markdown :deep(> :first-child) {
  margin-top: 0;
}

.chat-markdown :deep(> :last-child) {
  margin-bottom: 0;
}

.chat-markdown :deep(p) {
  margin: 0 0 8px;
}

.chat-markdown :deep(h1),
.chat-markdown :deep(h2),
.chat-markdown :deep(h3),
.chat-markdown :deep(h4),
.chat-markdown :deep(h5),
.chat-markdown :deep(h6) {
  margin: 12px 0 4px;
  font-weight: 600;
  line-height: 1.35;
}

.chat-markdown :deep(h1) {
  font-size: 18px;
}

.chat-markdown :deep(h2) {
  font-size: 16px;
}

.chat-markdown :deep(h3),
.chat-markdown :deep(h4),
.chat-markdown :deep(h5),
.chat-markdown :deep(h6) {
  font-size: 14px;
}

.chat-markdown :deep(ul),
.chat-markdown :deep(ol) {
  padding-left: 22px;
  margin: 0 0 8px;
}

.chat-markdown :deep(ul) {
  list-style-type: disc;
}

.chat-markdown :deep(ol) {
  list-style-type: decimal;
}

.chat-markdown :deep(li ul) {
  list-style-type: circle;
}

.chat-markdown :deep(ol ol) {
  list-style-type: lower-alpha;
}

.chat-markdown :deep(li > ul),
.chat-markdown :deep(li > ol) {
  margin: 2px 0 0;
}

.chat-markdown :deep(li) {
  margin: 2px 0;
}

.chat-markdown :deep(li::marker) {
  color: hsl(var(--muted-foreground));
}

.chat-markdown :deep(a) {
  color: hsl(var(--primary));
  overflow-wrap: anywhere;
  text-decoration: underline;
}

.chat-markdown :deep(.mud-md-link-unsafe) {
  color: inherit;
  text-decoration: none;
}

.chat-markdown :deep(.mud-md-image) {
  display: inline-flex;
  padding: 0 4px;
  font-size: 12px;
  color: hsl(var(--muted-foreground));
  text-decoration: none;
  border: 1px dashed hsl(var(--border));
  border-radius: 4px;
}

.chat-markdown :deep(code) {
  padding: 1px 4px;
  font-family: ui-monospace, sfmono-regular, menlo, consolas, monospace;
  font-size: 0.92em;
  background: hsl(var(--accent));
  border-radius: 4px;
}

.chat-markdown :deep(pre) {
  position: relative;
  padding: 12px;
  margin: 0 0 8px;
  overflow-x: auto;
  background: hsl(var(--accent));
  border-radius: 6px;
}

.chat-markdown :deep(pre code) {
  padding: 0;
  font-size: 12px;
  background: transparent;
}

.chat-markdown :deep(.mud-md-table-wrap) {
  margin: 0 0 8px;
  overflow-x: auto;
}

.chat-markdown :deep(table) {
  width: 100%;
  font-size: 12px;
  border-collapse: collapse;
}

.chat-markdown :deep(th),
.chat-markdown :deep(td) {
  padding: 4px 8px;
  text-align: left;
  white-space: nowrap;
  border: 1px solid hsl(var(--border));
}

.chat-markdown :deep(th) {
  font-weight: 600;
  background: hsl(var(--accent));
}

.chat-markdown :deep(blockquote) {
  padding: 4px 12px;
  margin: 0 0 8px;
  color: hsl(var(--muted-foreground));
  border-left: 3px solid hsl(var(--border));
}

.chat-markdown :deep(hr) {
  height: 1px;
  margin: 12px 0;
  background: hsl(var(--border));
  border: 0;
}

.chat-markdown :deep(.mud-md-truncated) {
  margin: 8px 0 0;
  font-size: 12px;
  color: hsl(var(--muted-foreground));
}

.chat-markdown :deep(.mud-md-copy) {
  position: absolute;
  top: 6px;
  right: 6px;
  padding: 2px 8px;
  font-size: 12px;
  line-height: 18px;
  color: inherit;
  cursor: pointer;
  background: rgb(127 127 127 / 18%);
  border: none;
  border-radius: 4px;
  opacity: 0;
  transition: opacity 0.15s ease;
}

.chat-markdown :deep(pre:hover .mud-md-copy),
.chat-markdown :deep(.mud-md-copy:focus-visible) {
  opacity: 1;
}

@media (hover: none) {
  .chat-markdown :deep(.mud-md-copy) {
    opacity: 1;
  }
}

/* 精简的 Prism token 配色：不引入整套主题，浅/深色都可读 */
.chat-markdown :deep(.token.comment),
.chat-markdown :deep(.token.prolog),
.chat-markdown :deep(.token.doctype) {
  color: #6b7280;
}

.chat-markdown :deep(.token.keyword),
.chat-markdown :deep(.token.selector),
.chat-markdown :deep(.token.important) {
  color: #7c3aed;
}

.chat-markdown :deep(.token.string),
.chat-markdown :deep(.token.attr-value) {
  color: #15803d;
}

.chat-markdown :deep(.token.number),
.chat-markdown :deep(.token.boolean) {
  color: #b45309;
}

.chat-markdown :deep(.token.function),
.chat-markdown :deep(.token.class-name) {
  color: #1d4ed8;
}
</style>
