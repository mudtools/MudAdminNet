import type { Ref } from 'vue';

import type { MarkdownLabelsInput } from '../core/mermaid/placeholder.js';

import { nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';

import { copyText as defaultCopyText } from '../core/clipboard.js';
import { createMarkdownDecorator } from '../core/decorator.js';
import { isMermaidFence } from '../core/mermaid/placeholder.js';
import { createChatMarkdown } from '../core/renderer.js';
import { createPaintScheduler } from '../core/scheduler.js';
import {
  findUnclosedFence,
  normalizeStreamingMarkdown,
} from '../core/stream.js';

/** 组件到渲染管线的响应式绑定：全部用 getter 读取，避免构造期快照丢响应式。 */
export interface MarkdownContentBindings {
  allowRemoteImages: () => boolean;
  citationLabel?: () =>
    ((index: number) => null | string | undefined) | undefined;
  citations: () => null | readonly unknown[] | undefined;
  content: () => string;
  copyText?: () => ((text: string) => Promise<void>) | undefined;
  highlight?: () =>
    ((code: HTMLElement, language: null | string) => void) | undefined;
  labels?: () => MarkdownLabelsInput | undefined;
  mermaid: () => boolean;
  onCitationClick?: () => ((index: number) => void) | undefined;
  /** 可选外部根节点 ref（组件需要显式声明模板 ref 时传入） */
  root?: Ref<HTMLElement | undefined>;
  streaming: () => boolean;
}

export interface MarkdownContentRuntime {
  html: Ref<string>;
  paint: () => void;
  root: Ref<HTMLElement | undefined>;
}

/**
 * 对话 Markdown 渲染管线（三端共用）：
 * 集中管理 renderer/decorator 的构造期选项重建、流式节流与生命周期清理。
 */
export function useMarkdownContent(
  bindings: MarkdownContentBindings,
): MarkdownContentRuntime {
  const root = bindings.root ?? ref<HTMLElement>();
  const html = ref('');
  let disposed = false;

  let renderer = createRenderer();
  let decorator = buildDecorator();

  const scheduler = createPaintScheduler(paint, 80);

  function createRenderer() {
    return createChatMarkdown({
      allowRemoteImages: bindings.allowRemoteImages(),
      labels: bindings.labels?.(),
      mermaid: bindings.mermaid(),
    });
  }

  function buildDecorator() {
    return createMarkdownDecorator({
      citationCount: () => bindings.citations()?.length ?? 0,
      citationLabel: (index) => bindings.citationLabel?.()?.(index),
      copyText: (text) => (bindings.copyText?.() ?? defaultCopyText)(text),
      highlight: (code, language) => bindings.highlight?.()?.(code, language),
      labels: bindings.labels?.(),
      mermaid: bindings.mermaid(),
      onCitationClick: (index) => bindings.onCitationClick?.()?.(index),
    });
  }

  function rebuild() {
    if (disposed) {
      return;
    }
    decorator.dispose();
    renderer = createRenderer();
    decorator = buildDecorator();
    paint();
  }

  function paint() {
    if (disposed) {
      return;
    }
    const content = bindings.content();
    const streaming = bindings.streaming();
    const normalized = normalizeStreamingMarkdown(content);
    let truncatedFenceLine: number | undefined;
    if (!streaming && content) {
      const unclosed = findUnclosedFence(normalized);
      if (unclosed && isMermaidFence(unclosed.info)) {
        truncatedFenceLine = unclosed.line;
      }
    }
    html.value = content
      ? renderer.render(normalized, { truncatedFenceLine })
      : '';
    // 即使 html 未变化（如仅 streaming 翻转为 false），也要在 DOM 落地后重跑装饰，
    // 否则"结束帧无内容变化"时 pending 图表永远不会被渲染。
    void nextTick(() => {
      if (!disposed && root.value) {
        decorator.decorate(root.value, { streaming: bindings.streaming() });
      }
    });
  }

  watch(
    () => {
      const citations = bindings.citations();
      return [
        bindings.content(),
        bindings.streaming(),
        citations,
        citations?.length,
        bindings.citationLabel?.(),
      ] as const;
    },
    ([, streaming]) => {
      if (streaming) {
        scheduler.schedule();
        return;
      }
      // 结束帧立即渲染，避免最后一段内容停在节流队列里
      scheduler.flush();
    },
  );

  // mermaid / allowRemoteImages / labels 是解析与装饰的构造期选项：
  // 变化时释放旧装饰器并重建，保证组件 prop 切换立即生效。
  watch(
    () =>
      [
        bindings.mermaid(),
        bindings.allowRemoteImages(),
        bindings.labels?.(),
      ] as const,
    () => rebuild(),
  );

  onMounted(paint);

  onBeforeUnmount(() => {
    disposed = true;
    scheduler.cancel();
    decorator.dispose();
  });

  return { html, paint, root };
}
