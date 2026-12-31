import type { MermaidOptions, MermaidRenderPort } from '../mermaid/index.js';
import type { MarkdownLabels } from '../mermaid/placeholder.js';
import type { ScheduleReset } from './code-blocks.js';

import {
  createMermaidPort,
  MermaidRenderError,
  normalizeMermaidOptions,
  resolveThemeForRoot,
} from '../mermaid/index.js';
import {
  MERMAID_BAR_SELECTOR,
  MERMAID_CANVAS_SELECTOR,
  MERMAID_MESSAGES,
  MERMAID_NOTE_SELECTOR,
  MERMAID_SELECTOR,
  MERMAID_SOURCE_SELECTOR,
  MERMAID_STATE_ATTR,
  MERMAID_TRUNCATED_ATTR,
} from '../mermaid/placeholder.js';
import { clearMermaidFailure } from '../mermaid/runtime.js';
import { mermaidThemeSignature, watchMermaidTheme } from '../mermaid/theme.js';

export interface MermaidDecoratorOptions {
  copyText: (text: string) => Promise<void>;
  /** 装饰器实例标识：实例重建后替换旧工具条，避免沿用旧节点监听 */
  instanceId: string;
  labels: MarkdownLabels;
  mermaid?: boolean | MermaidOptions;
  /** 测试注入：跳过动态 import 与真实布局 */
  mermaidPort?: MermaidRenderPort;
  scheduleReset: ScheduleReset;
}

export interface MermaidDecorator {
  decorate(root: HTMLElement, streaming: boolean): void;
  dispose(): void;
}

/** 图表已经占用配额（或已得出结论）的状态，用于数量上限统计。 */
const COUNTED_STATES = new Set(['done', 'error', 'queued', 'truncated']);

function readState(figure: Element): null | string {
  return figure.getAttribute(MERMAID_STATE_ATTR);
}

function setState(figure: Element, state: string) {
  figure.setAttribute(MERMAID_STATE_ATTR, state);
}

function readSource(figure: Element): string {
  return figure.querySelector('code')?.textContent ?? '';
}

function setNote(figure: Element, text: string, visible: boolean) {
  const note = figure.querySelector<HTMLElement>(MERMAID_NOTE_SELECTOR);
  if (!note) {
    return;
  }
  note.textContent = text;
  note.hidden = !visible;
}

function failureMessage(error: unknown, labels: MarkdownLabels): string {
  const messages = labels.mermaid;
  if (error instanceof MermaidRenderError) {
    return error.reason === 'timeout'
      ? messages.timeout
      : error.reason === 'load'
        ? messages.loadFailed
        : messages.syntaxError;
  }
  return messages.syntaxError;
}

/** 清理已脱离文档的待观察节点，避免流式重绘后 observer 长期持有旧 figure。 */
export function createMermaidDecorator(
  options: MermaidDecoratorOptions,
): MermaidDecorator {
  const { enabled, options: mermaidOptions } = normalizeMermaidOptions(
    options.mermaid,
  );
  const { labels } = options;
  const messages = { ...MERMAID_MESSAGES, ...labels.mermaid };
  const port = options.mermaidPort ?? createMermaidPort(mermaidOptions);

  let disposed = false;
  let currentRoot: HTMLElement | null = null;
  let currentStreaming = false;
  let watchedDoc: Document | null = null;
  let observer: IntersectionObserver | null = null;
  let unwatchTheme: (() => void) | null = null;
  let themeSignature: null | string = null;
  let taskSequence = 0;
  const pendingRuns = new Map<Element, () => void>();
  const boundBars = new WeakSet<Element>();
  const figureEpochs = new WeakMap<Element, number>();

  function bumpEpoch(figure: Element): number {
    const next = (figureEpochs.get(figure) ?? 0) + 1;
    figureEpochs.set(figure, next);
    return next;
  }

  function isCurrentEpoch(figure: Element, epoch: number): boolean {
    return (figureEpochs.get(figure) ?? 0) === epoch;
  }

  function isStale(figure: Element) {
    return disposed || !figure.isConnected;
  }

  function cancelPending(figure: Element) {
    pendingRuns.delete(figure);
    observer?.unobserve(figure);
  }

  function commit(figure: Element, svg: string) {
    const canvas = figure.querySelector<HTMLElement>(MERMAID_CANVAS_SELECTOR);
    if (!canvas) {
      return;
    }
    // SVG 已在运行时用 DOMPurify（SVG profile）净化
    canvas.innerHTML = svg;
    canvas.hidden = false;
    const source = figure.querySelector<HTMLElement>(MERMAID_SOURCE_SELECTOR);
    if (source) {
      source.hidden = true;
    }
    const bar = figure.querySelector<HTMLElement>(MERMAID_BAR_SELECTOR);
    if (bar) {
      bar.hidden = false;
    }
    const retry = figure.querySelector<HTMLElement>(
      '[data-mermaid-action="retry"]',
    );
    if (retry) {
      retry.hidden = true;
    }
    const toggle = figure.querySelector<HTMLElement>(
      '[data-mermaid-action="toggle"]',
    );
    if (toggle) {
      toggle.hidden = false;
      toggle.textContent = messages.showCode;
      toggle.setAttribute('aria-expanded', 'false');
    }
    setNote(figure, '', false);
    setState(figure, 'done');
  }

  function fail(figure: Element, error: unknown) {
    setState(figure, 'error');
    setNote(figure, failureMessage(error, labels), true);
    const source = figure.querySelector<HTMLElement>(MERMAID_SOURCE_SELECTOR);
    if (source) {
      source.hidden = false;
    }
    const bar = figure.querySelector<HTMLElement>(MERMAID_BAR_SELECTOR);
    if (bar) {
      bar.hidden = false;
    }
    const toggle = figure.querySelector<HTMLElement>(
      '[data-mermaid-action="toggle"]',
    );
    if (toggle) {
      toggle.hidden = true;
    }
    const retry = figure.querySelector<HTMLElement>(
      '[data-mermaid-action="retry"]',
    );
    if (retry) {
      retry.hidden = false;
    }
  }

  function bindBar(figure: Element) {
    let bar = figure.querySelector<HTMLElement>(MERMAID_BAR_SELECTOR);
    if (!bar) {
      return;
    }
    if (bar.dataset.decorator !== options.instanceId) {
      // 组件重建后旧装饰器已释放：克隆替换工具条以丢弃旧节点事件监听
      const fresh = bar.cloneNode(true) as HTMLElement;
      bar.replaceWith(fresh);
      bar = fresh;
    }
    bar.dataset.decorator = options.instanceId;
    if (boundBars.has(bar)) {
      return;
    }
    boundBars.add(bar);

    const copyButton = bar.querySelector<HTMLButtonElement>(
      '[data-mermaid-action="copy"]',
    );
    if (copyButton) {
      let cancelReset: (() => void) | null = null;
      copyButton.addEventListener('click', async () => {
        if (disposed) {
          return;
        }
        try {
          await options.copyText(readSource(figure));
          if (disposed) {
            return;
          }
          copyButton.textContent = messages.copied;
        } catch {
          if (disposed) {
            return;
          }
          copyButton.textContent = messages.copyFailed;
        }
        cancelReset?.();
        cancelReset = options.scheduleReset(() => {
          copyButton.textContent = messages.copy;
        });
      });
    }

    bar
      .querySelector('[data-mermaid-action="toggle"]')
      ?.addEventListener('click', (event) => {
        if (disposed) {
          return;
        }
        const button = event.currentTarget as HTMLButtonElement;
        const canvas = figure.querySelector<HTMLElement>(
          MERMAID_CANVAS_SELECTOR,
        );
        const source = figure.querySelector<HTMLElement>(
          MERMAID_SOURCE_SELECTOR,
        );
        if (!canvas || !source) {
          return;
        }
        const revealCode = canvas.hidden === false;
        canvas.hidden = revealCode;
        source.hidden = !revealCode;
        button.textContent = revealCode
          ? messages.showDiagram
          : messages.showCode;
        button.setAttribute('aria-expanded', revealCode ? 'true' : 'false');
      });

    bar
      .querySelector('[data-mermaid-action="retry"]')
      ?.addEventListener('click', () => {
        if (disposed) {
          return;
        }
        const source = readSource(figure);
        const root = currentRoot ?? (figure as HTMLElement);
        const theme = resolveThemeForRoot(root, mermaidOptions);
        clearMermaidFailure(theme, source);
        const canvas = figure.querySelector<HTMLElement>(
          MERMAID_CANVAS_SELECTOR,
        );
        if (canvas) {
          canvas.innerHTML = '';
          canvas.hidden = true;
        }
        bar.hidden = true;
        setNote(figure, '', false);
        setState(figure, 'pending');
        cancelPending(figure);
        bumpEpoch(figure);
        enqueue(root, figure);
      });
  }

  function enqueue(root: HTMLElement, figure: Element) {
    const source = readSource(figure);
    if (!source.trim()) {
      bumpEpoch(figure);
      setState(figure, 'skipped');
      setNote(figure, messages.syntaxError, true);
      return;
    }
    if (source.length > mermaidOptions.maxSourceLength) {
      bumpEpoch(figure);
      setState(figure, 'skipped');
      setNote(figure, messages.skippedLength, true);
      return;
    }
    bindBar(figure);

    const theme = resolveThemeForRoot(root, mermaidOptions);
    themeSignature = mermaidThemeSignature(theme);
    const epoch = bumpEpoch(figure);
    setState(figure, 'queued');

    port
      .render(source, {
        id: `decor-${(taskSequence += 1)}`,
        isStale: () => isStale(figure) || !isCurrentEpoch(figure, epoch),
        root: figure as HTMLElement,
        theme,
      })
      .then((svg) => {
        if (
          isStale(figure) ||
          !isCurrentEpoch(figure, epoch) ||
          readState(figure) !== 'queued'
        ) {
          return;
        }
        commit(figure, svg);
      })
      .catch((error: unknown) => {
        if (
          isStale(figure) ||
          !isCurrentEpoch(figure, epoch) ||
          readState(figure) !== 'queued'
        ) {
          return;
        }
        fail(figure, error);
      });
  }

  function observe(root: HTMLElement, figure: Element) {
    setState(figure, 'queued');
    if (typeof IntersectionObserver !== 'function') {
      enqueue(root, figure);
      return;
    }
    observer ??= new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (!entry.isIntersecting) {
            continue;
          }
          const run = pendingRuns.get(entry.target);
          if (!run) {
            continue;
          }
          pendingRuns.delete(entry.target);
          observer?.unobserve(entry.target);
          run();
        }
      },
      { rootMargin: '200px' },
    );
    pendingRuns.set(figure, () => {
      if (isStale(figure) || readState(figure) !== 'queued') {
        return;
      }
      enqueue(root, figure);
    });
    observer.observe(figure);
  }

  function collect(root: HTMLElement, streaming: boolean) {
    for (const figure of Array.from(pendingRuns.keys())) {
      if (!figure.isConnected) {
        cancelPending(figure);
      }
    }
    const figures = Array.from(root.querySelectorAll(MERMAID_SELECTOR));
    if (figures.length === 0) {
      return;
    }
    for (const figure of figures) {
      bindBar(figure);
    }
    ensureThemeWatch();
    if (themeSignature === null) {
      themeSignature = mermaidThemeSignature(
        resolveThemeForRoot(root, mermaidOptions),
      );
    }

    let used = figures.filter((figure) =>
      COUNTED_STATES.has(readState(figure) ?? ''),
    ).length;

    for (const figure of figures) {
      if ((readState(figure) ?? 'pending') !== 'pending') {
        continue;
      }
      if (!enabled) {
        setState(figure, 'skipped');
        setNote(figure, '', false);
        continue;
      }
      if (streaming) {
        continue;
      }
      if (figure.getAttribute(MERMAID_TRUNCATED_ATTR) === 'true') {
        setState(figure, 'truncated');
        setNote(figure, messages.truncated, true);
        continue;
      }
      if (used >= mermaidOptions.maxDiagrams) {
        setState(figure, 'skipped');
        setNote(figure, messages.skippedCount, true);
        continue;
      }
      used += 1;
      observe(root, figure);
    }
  }

  function ensureThemeWatch() {
    const root = currentRoot;
    if (!root) {
      return;
    }
    const doc = root.ownerDocument;
    if (unwatchTheme && watchedDoc === doc) {
      return;
    }
    unwatchTheme?.();
    watchedDoc = doc;
    unwatchTheme = watchMermaidTheme(() => {
      const current = currentRoot;
      if (disposed || !current) {
        return;
      }
      const next = mermaidThemeSignature(
        resolveThemeForRoot(current, mermaidOptions),
      );
      if (next === themeSignature) {
        return;
      }
      themeSignature = next;
      for (const figure of Array.from(
        current.querySelectorAll(MERMAID_SELECTOR),
      )) {
        const state = readState(figure);
        if (state !== 'done' && state !== 'queued') {
          continue;
        }
        // 失效进行中的任务与待观察回调，避免旧主题结果在切换后写回
        bumpEpoch(figure);
        cancelPending(figure);
        const canvas = figure.querySelector<HTMLElement>(
          MERMAID_CANVAS_SELECTOR,
        );
        if (canvas) {
          canvas.innerHTML = '';
          canvas.hidden = true;
        }
        const source = figure.querySelector<HTMLElement>(
          MERMAID_SOURCE_SELECTOR,
        );
        if (source) {
          source.hidden = false;
        }
        const bar = figure.querySelector<HTMLElement>(MERMAID_BAR_SELECTOR);
        if (bar) {
          bar.hidden = true;
        }
        setNote(figure, '', false);
        setState(figure, 'pending');
      }
      collect(current, currentStreaming);
    }, doc);
  }

  function decorate(root: HTMLElement, streaming: boolean) {
    if (disposed || !root) {
      return;
    }
    currentRoot = root;
    currentStreaming = streaming;
    collect(root, streaming);
  }

  function dispose() {
    disposed = true;
    observer?.disconnect();
    observer = null;
    pendingRuns.clear();
    unwatchTheme?.();
    unwatchTheme = null;
    watchedDoc = null;
    currentRoot = null;
  }

  return { decorate, dispose };
}
