import type { MermaidOptions, MermaidRenderPort } from './mermaid/index.js';

/**
 * 渲染结果装饰器（实例级）。
 *
 * 相比旧的 `decorateMarkdownDom(root)`，这里多做了三件事：
 * 1. 表格包裹、复制按钮、代码高亮、Mermaid 调度统一由实例编排；
 * 2. 具备生命周期：`dispose()` 后队列任务与观察器全部失效，不再写回 DOM；
 * 3. 流式期间只做同步装饰，Mermaid 等到结束帧才渲染（避免整树重写反复销毁图表）。
 */
import { copyText as defaultCopyText } from './clipboard.js';
import {
  createMermaidPort,
  MermaidRenderError,
  normalizeMermaidOptions,
  resolveThemeForRoot,
} from './mermaid/index.js';
import {
  MERMAID_BAR_SELECTOR,
  MERMAID_CANVAS_SELECTOR,
  MERMAID_FIGURE_CLASS,
  MERMAID_MESSAGES,
  MERMAID_NOTE_SELECTOR,
  MERMAID_SELECTOR,
  MERMAID_SOURCE_SELECTOR,
  MERMAID_STATE_ATTR,
  MERMAID_TRUNCATED_ATTR,
} from './mermaid/placeholder.js';
import { clearMermaidFailure } from './mermaid/runtime.js';
import { mermaidThemeSignature, watchMermaidTheme } from './mermaid/theme.js';

const TABLE_WRAP_CLASS = 'mud-md-table-wrap';
const COPY_CLASS = 'mud-md-copy';
const CITE_CLASS = 'mud-md-cite';
/** 正文引用标记：仅识别 [数字]，且限定位数避免误伤超长数字片段。 */
const CITE_PATTERN = /\[(\d{1,9})\]/g;
/** 这些祖先内的文本属于代码或链接，不参与引用角标替换。 */
const CITE_SKIP_ANCESTOR = 'a, code, pre';

export interface MarkdownDecoratorOptions {
  /** 复制实现（默认内置 Clipboard + execCommand 回落） */
  copyText?: (text: string) => Promise<void>;
  /** 本轮引用条数；≥1 时把正文 [k] 渲染为可点击角标，否则清理残留角标 */
  citationCount?: (() => number) | number;
  /** 角标可访问名称（index 为 1 基编号，默认「查看引用 k」） */
  citationLabel?: (index: number) => null | string | undefined;
  /** 角标点击回调（index 为 0 基下标，对应 citations 数组元素） */
  onCitationClick?: (index: number) => void;
  /** 代码块高亮回调（PC 注入 Prism；APP 不传） */
  highlight?: (code: HTMLElement, language: null | string) => void;
  mermaid?: boolean | MermaidOptions;
  /** 测试注入：跳过动态 import 与真实布局 */
  mermaidPort?: MermaidRenderPort;
}

export interface MarkdownDecorator {
  /**
   * 对渲染后的容器做幂等装饰。
   * `streaming` 为 true 时只做表格/复制/高亮，不渲染 Mermaid。
   */
  decorate(root: HTMLElement, state?: { streaming?: boolean }): void;
  /** 取消该实例全部排队任务并断开观察器 */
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

function failureMessage(error: unknown): string {
  if (error instanceof MermaidRenderError) {
    return error.reason === 'timeout'
      ? MERMAID_MESSAGES.timeout
      : error.reason === 'load'
        ? MERMAID_MESSAGES.loadFailed
        : MERMAID_MESSAGES.syntaxError;
  }
  return MERMAID_MESSAGES.syntaxError;
}

/** 给已渲染容器补表格横向滚动容器（重复调用幂等）。 */
function decorateTables(root: HTMLElement) {
  for (const table of Array.from(root.querySelectorAll('table'))) {
    if (table.parentElement?.classList.contains(TABLE_WRAP_CLASS)) {
      continue;
    }
    const wrapper = root.ownerDocument.createElement('div');
    wrapper.className = TABLE_WRAP_CLASS;
    table.replaceWith(wrapper);
    wrapper.append(table);
  }
}

/** 给普通代码块补复制按钮与高亮；Mermaid 源码块由图表工具条负责。 */
function decorateCodeBlocks(
  root: HTMLElement,
  options: {
    copyText: (text: string) => Promise<void>;
    highlight?: (code: HTMLElement, language: null | string) => void;
  },
) {
  for (const pre of Array.from(root.querySelectorAll('pre'))) {
    if (pre.closest(`.${MERMAID_FIGURE_CLASS}`)) {
      continue;
    }
    const code = pre.querySelector('code');
    if (!code) {
      continue;
    }
    const language =
      Array.from(code.classList)
        .find((name) => name.startsWith('language-'))
        ?.slice('language-'.length) ?? null;
    options.highlight?.(code as HTMLElement, language);
    if (pre.querySelector(`.${COPY_CLASS}`)) {
      continue;
    }
    const button = root.ownerDocument.createElement('button');
    button.type = 'button';
    button.className = COPY_CLASS;
    button.textContent = '复制';
    button.addEventListener('click', async () => {
      try {
        await options.copyText(code.textContent ?? '');
        button.textContent = '已复制';
      } catch {
        button.textContent = '复制失败';
      }
      window.setTimeout(() => {
        button.textContent = '复制';
      }, 1500);
    });
    pre.append(button);
  }
}

/** 把已生成的角标按钮还原为 [k] 纯文本，保证 citations 变化时可重复装饰。 */
function restoreCitationButtons(root: HTMLElement) {
  const doc = root.ownerDocument;
  for (const button of Array.from(
    root.querySelectorAll<HTMLButtonElement>(`.${CITE_CLASS}`),
  )) {
    const index = button.dataset.citeIndex ?? '';
    button.replaceWith(doc.createTextNode(index ? `[${index}]` : ''));
  }
}

/**
 * 把正文中的 [k] 标记替换为引用角标（PRD-32 FR-1.1~1.6）。
 *
 * 约束：只处理纯文本节点（跳过 a/code/pre）；只识别 1..citationCount 的编号，
 * 越界保持原样；重复调用先还原旧角标再重建，因此流式重绘与 citations 补帧都幂等。
 */
function decorateCitations(
  root: HTMLElement,
  options: {
    citationCount?: (() => number) | number;
    citationLabel?: (index: number) => null | string | undefined;
    onCitationClick?: (index: number) => void;
  },
) {
  restoreCitationButtons(root);
  const rawCount = options.citationCount;
  const count =
    typeof rawCount === 'function'
      ? Math.max(0, Math.floor(rawCount()))
      : Math.max(0, Math.floor(rawCount ?? 0));
  if (count === 0 || !('createTreeWalker' in root.ownerDocument)) {
    return;
  }
  const doc = root.ownerDocument;
  const walker = doc.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  const targets: Text[] = [];
  for (let node = walker.nextNode(); node; node = walker.nextNode()) {
    const text = (node as Text).nodeValue ?? '';
    // 空文本、以及 a/code/pre 内的文本都不参与引用角标替换。
    if (!text || (node as Text).parentElement?.closest(CITE_SKIP_ANCESTOR)) {
      continue;
    }
    if (new RegExp(CITE_PATTERN.source, 'g').test(text)) {
      targets.push(node as Text);
    }
  }

  for (const textNode of targets) {
    const text = textNode.nodeValue ?? '';
    const parts: Node[] = [];
    let cursor = 0;
    for (const match of text.matchAll(new RegExp(CITE_PATTERN.source, 'g'))) {
      const offset = match.index ?? 0;
      const value = Number(match[1]);
      if (value < 1 || value > count) {
        continue;
      }
      if (offset > cursor) {
        parts.push(doc.createTextNode(text.slice(cursor, offset)));
      }
      const button = doc.createElement('button');
      button.type = 'button';
      button.className = CITE_CLASS;
      button.dataset.citeIndex = String(value);
      button.textContent = String(value);
      button.setAttribute(
        'aria-label',
        options.citationLabel?.(value) ?? `查看引用 ${value}`,
      );
      button.addEventListener('click', () => {
        options.onCitationClick?.(value - 1);
      });
      parts.push(button);
      cursor = offset + match[0].length;
    }
    if (parts.length === 0) {
      continue;
    }
    if (cursor < text.length) {
      parts.push(doc.createTextNode(text.slice(cursor)));
    }
    const parent = textNode.parentNode;
    if (!parent) {
      continue;
    }
    for (const part of parts) {
      parent.insertBefore(part, textNode);
    }
    parent.removeChild(textNode);
  }
}

export function createMarkdownDecorator(
  options: MarkdownDecoratorOptions = {},
): MarkdownDecorator {
  const { enabled, options: mermaidOptions } = normalizeMermaidOptions(
    options.mermaid,
  );
  const copy = options.copyText ?? defaultCopyText;
  const port = options.mermaidPort ?? createMermaidPort(mermaidOptions);

  let disposed = false;
  let currentRoot: HTMLElement | null = null;
  let observer: IntersectionObserver | null = null;
  let unwatchTheme: (() => void) | null = null;
  let themeSignature: null | string = null;
  let taskSequence = 0;
  const pendingRuns = new Map<Element, () => void>();
  const boundBars = new WeakSet<Element>();

  function isStale(figure: Element) {
    return disposed || !figure.isConnected;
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
      toggle.textContent = MERMAID_MESSAGES.showCode;
      toggle.setAttribute('aria-expanded', 'false');
    }
    setNote(figure, '', false);
    setState(figure, 'done');
  }

  function fail(figure: Element, error: unknown) {
    setState(figure, 'error');
    setNote(figure, failureMessage(error), true);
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
    const bar = figure.querySelector<HTMLElement>(MERMAID_BAR_SELECTOR);
    if (!bar || boundBars.has(bar)) {
      return;
    }
    boundBars.add(bar);

    bar
      .querySelector('[data-mermaid-action="copy"]')
      ?.addEventListener('click', async (event) => {
        const button = event.currentTarget as HTMLButtonElement;
        try {
          await copy(readSource(figure));
          button.textContent = MERMAID_MESSAGES.copied;
        } catch {
          button.textContent = MERMAID_MESSAGES.copyFailed;
        }
        window.setTimeout(() => {
          button.textContent = MERMAID_MESSAGES.copy;
        }, 1500);
      });

    bar
      .querySelector('[data-mermaid-action="toggle"]')
      ?.addEventListener('click', (event) => {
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
          ? MERMAID_MESSAGES.showDiagram
          : MERMAID_MESSAGES.showCode;
        button.setAttribute('aria-expanded', revealCode ? 'true' : 'false');
      });

    bar
      .querySelector('[data-mermaid-action="retry"]')
      ?.addEventListener('click', () => {
        const source = readSource(figure);
        const theme = resolveThemeForRoot(
          currentRoot ?? (figure as HTMLElement),
          mermaidOptions,
        );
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
        enqueue(currentRoot ?? (figure as HTMLElement), figure);
      });
  }

  function enqueue(root: HTMLElement, figure: Element) {
    const source = readSource(figure);
    if (!source.trim()) {
      setState(figure, 'skipped');
      setNote(figure, MERMAID_MESSAGES.syntaxError, true);
      return;
    }
    if (source.length > mermaidOptions.maxSourceLength) {
      setState(figure, 'skipped');
      setNote(figure, MERMAID_MESSAGES.skippedLength, true);
      return;
    }
    bindBar(figure);

    const theme = resolveThemeForRoot(root, mermaidOptions);
    themeSignature = mermaidThemeSignature(theme);
    setState(figure, 'queued');

    port
      .render(source, {
        id: `decor-${(taskSequence += 1)}`,
        isStale: () => isStale(figure),
        root: figure as HTMLElement,
        theme,
      })
      .then((svg) => {
        if (isStale(figure) || readState(figure) !== 'queued') {
          return;
        }
        commit(figure, svg);
      })
      .catch((error: unknown) => {
        if (isStale(figure) || readState(figure) !== 'queued') {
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
    const figures = Array.from(root.querySelectorAll(MERMAID_SELECTOR));
    if (figures.length === 0) {
      return;
    }
    ensureThemeWatch();

    let used = figures.filter((figure) =>
      COUNTED_STATES.has(readState(figure) ?? ''),
    ).length;

    for (const figure of figures) {
      if ((readState(figure) ?? 'pending') !== 'pending') {
        continue;
      }
      if (!enabled || streaming) {
        continue;
      }
      if (figure.getAttribute(MERMAID_TRUNCATED_ATTR) === 'true') {
        setState(figure, 'truncated');
        setNote(figure, MERMAID_MESSAGES.truncated, true);
        continue;
      }
      if (used >= mermaidOptions.maxDiagrams) {
        setState(figure, 'skipped');
        setNote(figure, MERMAID_MESSAGES.skippedCount, true);
        continue;
      }
      used += 1;
      observe(root, figure);
    }
  }

  function ensureThemeWatch() {
    if (unwatchTheme) {
      return;
    }
    unwatchTheme = watchMermaidTheme(() => {
      const root = currentRoot;
      if (disposed || !root) {
        return;
      }
      const next = mermaidThemeSignature(
        resolveThemeForRoot(root, mermaidOptions),
      );
      if (next === themeSignature) {
        return;
      }
      themeSignature = next;
      for (const figure of Array.from(
        root.querySelectorAll(MERMAID_SELECTOR),
      )) {
        if (readState(figure) !== 'done') {
          continue;
        }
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
        setState(figure, 'pending');
      }
      collect(root, false);
    });
  }

  function decorate(root: HTMLElement, state?: { streaming?: boolean }) {
    if (disposed || !root) {
      return;
    }
    currentRoot = root;
    decorateTables(root);
    decorateCodeBlocks(root, { copyText: copy, highlight: options.highlight });
    decorateCitations(root, {
      citationCount: options.citationCount,
      citationLabel: options.citationLabel,
      onCitationClick: options.onCitationClick,
    });
    collect(root, state?.streaming === true);
  }

  function dispose() {
    disposed = true;
    observer?.disconnect();
    observer = null;
    pendingRuns.clear();
    unwatchTheme?.();
    unwatchTheme = null;
    currentRoot = null;
  }

  return { decorate, dispose };
}
