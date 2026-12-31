import type { MermaidRenderPort } from '../core/mermaid/index.js';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { createMarkdownDecorator } from '../core/decorator.js';
import { MermaidRenderError } from '../core/mermaid/index.js';
import { createChatMarkdown, renderChatMarkdown } from '../core/renderer.js';

/** 立即命中的可见性观察器：happy-dom 没有布局，真实 IO 永远不会触发。 */
class ImmediateIntersectionObserver {
  static readonly instances: ImmediateIntersectionObserver[] = [];
  readonly observed = new Set<Element>();
  private readonly callback: IntersectionObserverCallback;

  constructor(callback: IntersectionObserverCallback) {
    this.callback = callback;
    ImmediateIntersectionObserver.instances.push(this);
  }

  disconnect() {
    this.observed.clear();
  }

  observe(target: Element) {
    this.observed.add(target);
    this.callback(
      [{ isIntersecting: true, target } as IntersectionObserverEntry],
      this as unknown as IntersectionObserver,
    );
  }

  unobserve(target: Element) {
    this.observed.delete(target);
  }
}

interface RecordedCall {
  source: string;
  theme: { mode: string };
}

function createRoot(markdown: string) {
  const root = document.createElement('div');
  root.innerHTML = renderChatMarkdown(markdown);
  document.body.append(root);
  return root;
}

function createPort(
  impl?: (source: string, context: RecordedCall) => Promise<string>,
) {
  const calls: RecordedCall[] = [];
  const port: MermaidRenderPort = {
    render: async (source, context) => {
      const record = { source, theme: { mode: context.theme.mode } };
      calls.push(record);
      if (impl) {
        return impl(source, record);
      }
      return '<svg class="diagram"><text>ok</text></svg>';
    },
  };
  return { calls, port };
}

function flowSource(name: string) {
  return `\`\`\`mermaid\nflowchart TD\n  A[${name}] --> B\n\`\`\``;
}

const toggleOf = (figure: Element) =>
  figure.querySelector<HTMLButtonElement>('[data-mermaid-action="toggle"]');
const copyOf = (figure: Element) =>
  figure.querySelector<HTMLButtonElement>('[data-mermaid-action="copy"]');
const noteOf = (figure: Element) =>
  figure.querySelector<HTMLElement>('.mud-md-mermaid-note');
const canvasOf = (figure: Element) =>
  figure.querySelector<HTMLElement>('.mud-md-mermaid-canvas');
const stateOf = (figure: Element) => figure.getAttribute('data-mermaid-state');

function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('测试节点不存在');
  }
  return value;
}

beforeEach(() => {
  ImmediateIntersectionObserver.instances.length = 0;
  vi.stubGlobal('IntersectionObserver', ImmediateIntersectionObserver);
  document.documentElement.classList.remove('dark');
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  document.body.innerHTML = '';
  document.documentElement.classList.remove('dark');
});

describe('createMarkdownDecorator', () => {
  it('M-03 流式期间不发起 Mermaid 渲染', () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));

    decorator.decorate(root, { streaming: true });

    expect(calls).toHaveLength(0);
    expect(stateOf(must(root.querySelector('figure')))).toBe('pending');
    decorator.dispose();
  });

  it('M-04 结束流式后每图渲染一次并替换为 SVG', async () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));

    decorator.decorate(root, { streaming: true });
    decorator.decorate(root, { streaming: false });

    await vi.waitFor(() => expect(calls).toHaveLength(1));
    const figure = must(root.querySelector('figure'));
    await vi.waitFor(() => expect(stateOf(figure)).toBe('done'));
    expect(canvasOf(figure)?.innerHTML).toContain('<svg');
    expect(
      figure.querySelector<HTMLElement>('.mud-md-mermaid-source')?.hidden,
    ).toBe(true);
    decorator.dispose();
  });

  it('M-05 节点被替换后旧任务不写回 DOM', async () => {
    let release: (svg: string) => void = () => {};
    const { port } = createPort(
      () =>
        new Promise<string>((resolve) => {
          release = resolve;
        }),
    );
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });

    const oldFigure = must(root.querySelector('figure'));
    // 模拟流式重绘：整树替换
    root.innerHTML = renderChatMarkdown(flowSource('b'));
    release('<svg class="late"></svg>');
    await Promise.resolve();
    await Promise.resolve();

    expect(stateOf(oldFigure)).not.toBe('done');
    expect(oldFigure.isConnected).toBe(false);
    decorator.dispose();
  });

  it('M-09 暗色下传入 dark 主题', async () => {
    document.documentElement.classList.add('dark');
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));

    decorator.decorate(root, { streaming: false });

    await vi.waitFor(() => expect(calls).toHaveLength(1));
    expect(calls[0]?.theme.mode).toBe('dark');
    decorator.dispose();
  });

  it('M-10 超过图表数量上限时只保留源码', async () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const markdown = Array.from({ length: 6 }, (_, index) =>
      flowSource(`n${index}`),
    ).join('\n\n');
    const root = createRoot(markdown);

    decorator.decorate(root, { streaming: false });

    await vi.waitFor(() => expect(calls).toHaveLength(4));
    const figures = Array.from(root.querySelectorAll('figure'));
    expect(figures).toHaveLength(6);
    expect(stateOf(must(figures[4]))).toBe('skipped');
    expect(noteOf(must(figures[4]))?.textContent).toContain('超出上限');
    decorator.dispose();
  });

  it('M-10b 源码超长时不进入队列', () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({
      mermaid: { maxSourceLength: 30 },
      mermaidPort: port,
    });
    const root = createRoot(flowSource('x'.repeat(200)));

    decorator.decorate(root, { streaming: false });

    expect(calls).toHaveLength(0);
    expect(stateOf(must(root.querySelector('figure')))).toBe('skipped');
    decorator.dispose();
  });

  it('M-11 重复 decorate 幂等：不重复包表格、不重复加按钮、不重复渲染', async () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(
      ['| A | B |', '| --- | --- |', '| 1 | 2 |', '', flowSource('a')].join(
        '\n',
      ),
    );

    decorator.decorate(root, { streaming: false });
    await vi.waitFor(() => expect(calls).toHaveLength(1));
    decorator.decorate(root, { streaming: false });
    await new Promise((resolve) => setTimeout(resolve, 20));

    expect(root.querySelectorAll('.mud-md-table-wrap')).toHaveLength(1);
    expect(root.querySelectorAll('.mud-md-copy')).toHaveLength(0);
    expect(calls).toHaveLength(1);
    decorator.dispose();
  });

  it('M-12 dispose 后不再写回结果', async () => {
    let release: (svg: string) => void = () => {};
    const { port } = createPort(
      () =>
        new Promise<string>((resolve) => {
          release = resolve;
        }),
    );
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));

    decorator.dispose();
    release('<svg class="late"></svg>');
    await new Promise((resolve) => setTimeout(resolve, 10));

    expect(stateOf(figure)).toBe('queued');
    expect(canvasOf(figure)?.hidden).toBe(true);
    expect(ImmediateIntersectionObserver.instances[0]?.observed.size).toBe(0);
  });

  it('M-13 可访问性与工具条切换', async () => {
    const { port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));

    await vi.waitFor(() => expect(stateOf(figure)).toBe('done'));
    const canvas = must(canvasOf(figure));
    expect(canvas.getAttribute('role')).toBe('img');
    expect(canvas.getAttribute('aria-label')).toBe('Mermaid 图表');

    const toggle = must(toggleOf(figure));
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
    toggle.click();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    expect(canvas.hidden).toBe(true);
    expect(
      figure.querySelector<HTMLElement>('.mud-md-mermaid-source')?.hidden,
    ).toBe(false);
    decorator.dispose();
  });

  it('M-14 复制源码调用注入实现并给出反馈', async () => {
    const copyText = vi.fn().mockResolvedValue(undefined);
    const { port } = createPort();
    const decorator = createMarkdownDecorator({ copyText, mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));
    await vi.waitFor(() => expect(stateOf(figure)).toBe('done'));

    must(copyOf(figure)).click();

    await vi.waitFor(() =>
      expect(copyText).toHaveBeenCalledWith(
        expect.stringContaining('flowchart TD'),
      ),
    );
    await vi.waitFor(() => expect(copyOf(figure)?.textContent).toBe('已复制'));
    decorator.dispose();
  });

  it('M-15 未闭合的 mermaid 围栏标记 truncated 且不渲染', () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = document.createElement('div');
    root.innerHTML = createChatMarkdown().render(
      '```mermaid\nflowchart TD\n  A --> B',
      { truncatedFenceLine: 0 },
    );
    document.body.append(root);

    decorator.decorate(root, { streaming: false });

    expect(calls).toHaveLength(0);
    const figure = must(root.querySelector('figure'));
    expect(stateOf(figure)).toBe('truncated');
    expect(noteOf(figure)?.textContent).toContain('内容不完整');
    decorator.dispose();
  });

  it('M-16 主题变化后重渲染已完成图表', async () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    await vi.waitFor(() => expect(calls).toHaveLength(1));

    document.documentElement.classList.add('dark');

    await vi.waitFor(() => expect(calls).toHaveLength(2));
    expect(calls[1]?.theme.mode).toBe('dark');
    decorator.dispose();
  });

  it('M-08 渲染失败时保留源码并展示错误提示', async () => {
    const { port } = createPort(async () => {
      throw new MermaidRenderError('syntax');
    });
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));

    await vi.waitFor(() => expect(stateOf(figure)).toBe('error'));
    expect(noteOf(figure)?.textContent).toContain('语法错误');
    expect(
      figure.querySelector<HTMLElement>('.mud-md-mermaid-source')?.hidden,
    ).not.toBe(true);
    decorator.dispose();
  });

  it('M-02 占位内源码中的标签以文本存在', () => {
    const root = createRoot(
      '```mermaid\nflowchart TD\n  A["<img src=x onerror=alert(1)>"] --> B\n```',
    );
    expect(root.querySelector('figure img')).toBeNull();
    expect(root.querySelector('.mud-md-mermaid-source')?.textContent).toContain(
      '<img',
    );
  });
});

describe('引用角标', () => {
  it('C-01 正文 [k] 渲染为可点击角标并回调 1 基编号', () => {
    const onCitationClick = vi.fn();
    const decorator = createMarkdownDecorator({
      citationCount: 2,
      onCitationClick,
    });
    const root = createRoot('据[1]规定，参见[2]。');

    decorator.decorate(root);

    const buttons = Array.from(
      root.querySelectorAll<HTMLButtonElement>('.mud-md-cite'),
    );
    expect(buttons).toHaveLength(2);
    expect(buttons[0]?.textContent).toBe('1');
    expect(buttons[0]?.dataset.citeIndex).toBe('1');
    buttons[0]?.click();
    expect(onCitationClick).toHaveBeenCalledWith(1);
    decorator.dispose();
  });

  it('C-02 越界标记、代码与链接内的 [数字] 保持原文', () => {
    const decorator = createMarkdownDecorator({ citationCount: 1 });
    const root = createRoot(
      [
        '有效[1]、越界[9]、`[1]`、[1](http://example.com)。',
        '',
        '```',
        '[1]',
        '```',
      ].join('\n'),
    );

    decorator.decorate(root);

    expect(root.querySelectorAll('.mud-md-cite')).toHaveLength(1);
    expect(root.textContent).toContain('[9]');
    expect(root.querySelector('code')?.textContent).toBe('[1]');
    expect(root.querySelector('pre code')?.textContent?.trim()).toBe('[1]');
    // 渲染器会把 [1](url) 的链接文本规范为 1；无论哪种形态，a 内都不得出现角标。
    expect(root.querySelector('a')?.querySelector('.mud-md-cite')).toBeNull();
    decorator.dispose();
  });

  it('C-02b 手工 DOM 中 a/code/pre 内的 [1] 一律不生成角标', () => {
    const decorator = createMarkdownDecorator({ citationCount: 1 });
    const root = document.createElement('div');
    root.innerHTML =
      '<p>见<a href="http://example.com">[1]</a>与<code>[1]</code></p><pre>[1]</pre>';
    document.body.append(root);

    decorator.decorate(root);

    expect(root.querySelectorAll('.mud-md-cite')).toHaveLength(0);
    expect(root.textContent).toContain('[1]');
    decorator.dispose();
  });

  it('C-03 重复 decorate 幂等且 citations 收缩时还原旧角标', () => {
    let count = 2;
    const decorator = createMarkdownDecorator({ citationCount: () => count });
    const root = createRoot('[1][2][3]');

    decorator.decorate(root);
    expect(root.querySelectorAll('.mud-md-cite')).toHaveLength(2);
    decorator.decorate(root);
    expect(root.querySelectorAll('.mud-md-cite')).toHaveLength(2);

    count = 1;
    decorator.decorate(root);

    expect(root.querySelectorAll('.mud-md-cite')).toHaveLength(1);
    expect(root.textContent).toContain('[2]');
    expect(root.textContent).not.toContain('[1][2]');
    decorator.dispose();
  });

  it('C-04 citationCount 归零时清空残留角标', () => {
    let count = 1;
    const decorator = createMarkdownDecorator({ citationCount: () => count });
    const root = createRoot('见[1]');
    decorator.decorate(root);
    expect(root.querySelectorAll('.mud-md-cite')).toHaveLength(1);

    count = 0;
    decorator.decorate(root);

    expect(root.querySelectorAll('.mud-md-cite')).toHaveLength(0);
    expect(root.textContent?.trim()).toBe('见[1]');
    decorator.dispose();
  });

  it('C-05 citationLabel 作为角标可访问名称', () => {
    const decorator = createMarkdownDecorator({
      citationCount: 1,
      citationLabel: (index) => `引用 ${index}`,
    });
    const root = createRoot('见[1]');
    decorator.decorate(root);
    expect(root.querySelector('.mud-md-cite')?.getAttribute('aria-label')).toBe(
      '引用 1',
    );
    decorator.dispose();
  });

  it('C-06 负数与小数 citationCount 归一化，0 与超长数字不生成角标', () => {
    const decimal = createMarkdownDecorator({ citationCount: () => 2.9 });
    const root = createRoot('见[1][2][3][0][1234567890]');
    decimal.decorate(root);
    expect(
      Array.from(root.querySelectorAll('.mud-md-cite')).map(
        (button) => button.textContent,
      ),
    ).toEqual(['1', '2']);
    expect(root.textContent).toContain('[3]');
    expect(root.textContent).toContain('[0]');
    expect(root.textContent).toContain('[1234567890]');
    decimal.dispose();

    const negative = createMarkdownDecorator({ citationCount: () => -3 });
    const negativeRoot = createRoot('见[1]');
    negative.decorate(negativeRoot);
    expect(negativeRoot.querySelectorAll('.mud-md-cite')).toHaveLength(0);
    negative.dispose();
  });

  it('C-07 labels.citationFallback 提供默认可访问名称', () => {
    const decorator = createMarkdownDecorator({
      citationCount: 1,
      labels: { citationFallback: (index) => `引用来源 ${index}` },
    });
    const root = createRoot('见[1]');
    decorator.decorate(root);
    expect(root.querySelector('.mud-md-cite')?.getAttribute('aria-label')).toBe(
      '引用来源 1',
    );
    decorator.dispose();
  });

  it('C-08 默认角标可访问名称为「引用 k」', () => {
    const decorator = createMarkdownDecorator({ citationCount: 1 });
    const root = createRoot('见[1]');
    decorator.decorate(root);
    expect(root.querySelector('.mud-md-cite')?.getAttribute('aria-label')).toBe(
      '引用 1',
    );
    decorator.dispose();
  });
});

describe('代码块装饰', () => {
  it('普通代码块补复制按钮、执行高亮且重复 decorate 不重复高亮', async () => {
    const highlight = vi.fn();
    const copyText = vi.fn().mockResolvedValue(undefined);
    const decorator = createMarkdownDecorator({ copyText, highlight });
    const root = createRoot('```ts\nconst a = 1;\n```');

    decorator.decorate(root);

    const code = must(root.querySelector<HTMLElement>('pre code'));
    const button = must(root.querySelector<HTMLButtonElement>('.mud-md-copy'));
    expect(highlight).toHaveBeenCalledWith(code, 'ts');
    expect(button.textContent).toBe('复制');

    decorator.decorate(root);
    expect(highlight).toHaveBeenCalledTimes(1);
    expect(root.querySelectorAll('.mud-md-copy')).toHaveLength(1);

    button.click();
    await vi.waitFor(() => expect(button.textContent).toBe('已复制'));
    expect(copyText).toHaveBeenCalledWith(
      expect.stringContaining('const a = 1'),
    );
    decorator.dispose();
  });

  it('复制失败展示失败文案并支持 labels 覆盖', async () => {
    const copyText = vi.fn().mockRejectedValue(new Error('denied'));
    const decorator = createMarkdownDecorator({
      copyText,
      labels: { copy: 'Copy', copied: 'Done', copyFailed: 'Fail' },
    });
    const root = createRoot('```js\n1;\n```');

    decorator.decorate(root);
    const button = must(root.querySelector<HTMLButtonElement>('.mud-md-copy'));
    expect(button.textContent).toBe('Copy');

    button.click();
    await vi.waitFor(() => expect(button.textContent).toBe('Fail'));
    decorator.dispose();
  });

  it('dispose 后复制反馈定时器被清理，不再修改节点文本', async () => {
    vi.useFakeTimers();
    try {
      const copyText = vi.fn().mockResolvedValue(undefined);
      const decorator = createMarkdownDecorator({ copyText });
      const root = createRoot('```js\n1;\n```');
      decorator.decorate(root);
      const button = must(
        root.querySelector<HTMLButtonElement>('.mud-md-copy'),
      );
      button.click();
      await Promise.resolve();
      await Promise.resolve();
      expect(button.textContent).toBe('已复制');

      decorator.dispose();
      vi.advanceTimersByTime(2000);
      expect(button.textContent).toBe('已复制');
    } finally {
      vi.useRealTimers();
    }
  });
});

describe('Mermaid 异常与竞态', () => {
  it('空源码标记 skipped，不发起渲染', () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot('```mermaid\n   \n```');

    decorator.decorate(root, { streaming: false });

    expect(calls).toHaveLength(0);
    expect(stateOf(must(root.querySelector('figure')))).toBe('skipped');
    decorator.dispose();
  });

  it.each([
    ['timeout', '超时'],
    ['load', '加载失败'],
    ['syntax', '语法错误'],
  ] as const)('错误类型 %s 展示对应提示', async (reason, text) => {
    const { port } = createPort(async () => {
      throw new MermaidRenderError(reason);
    });
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));

    decorator.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));
    await vi.waitFor(() => expect(stateOf(figure)).toBe('error'));
    expect(noteOf(figure)?.textContent).toContain(text);
    decorator.dispose();
  });

  it('失败后点击重试清除失败记录并重新渲染', async () => {
    let attempt = 0;
    const { calls, port } = createPort(async () => {
      attempt += 1;
      if (attempt === 1) {
        throw new MermaidRenderError('syntax');
      }
      return '<svg class="retry-ok"></svg>';
    });
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));
    await vi.waitFor(() => expect(stateOf(figure)).toBe('error'));

    const retry = must(
      figure.querySelector<HTMLButtonElement>('[data-mermaid-action="retry"]'),
    );
    expect(retry.hidden).toBe(false);
    retry.click();

    await vi.waitFor(() => expect(stateOf(figure)).toBe('done'));
    expect(calls).toHaveLength(2);
    expect(canvasOf(figure)?.innerHTML).toContain('retry-ok');
    decorator.dispose();
  });

  it('主题切换使进行中的旧主题任务失效，不写回旧 SVG', async () => {
    const resolvers: Array<(svg: string) => void> = [];
    const { calls, port } = createPort(
      () =>
        new Promise<string>((resolve) => {
          resolvers.push(resolve);
        }),
    );
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));
    await vi.waitFor(() => expect(calls).toHaveLength(1));

    document.documentElement.classList.add('dark');
    await vi.waitFor(() => expect(calls).toHaveLength(2));

    resolvers[0]?.('<svg class="stale-old"></svg>');
    await Promise.resolve();
    await Promise.resolve();
    expect(stateOf(figure)).not.toBe('done');
    expect(canvasOf(figure)?.innerHTML).not.toContain('stale-old');

    resolvers[1]?.('<svg class="fresh-new"></svg>');
    await vi.waitFor(() => expect(stateOf(figure)).toBe('done'));
    expect(canvasOf(figure)?.innerHTML).toContain('fresh-new');
    decorator.dispose();
  });

  it('无 IntersectionObserver 时直接入队渲染', async () => {
    vi.stubGlobal('IntersectionObserver', undefined);
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));

    decorator.decorate(root, { streaming: false });

    await vi.waitFor(() => expect(calls).toHaveLength(1));
    decorator.dispose();
  });

  it('dispose 后再次 decorate 不产生副作用', () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    decorator.dispose();
    const root = createRoot(
      ['| A | B |', '| --- | --- |', '| 1 | 2 |', '', flowSource('a')].join(
        '\n',
      ),
    );

    decorator.decorate(root, { streaming: false });

    expect(root.querySelectorAll('.mud-md-table-wrap')).toHaveLength(0);
    expect(root.querySelectorAll('.mud-md-copy')).toHaveLength(0);
    expect(calls).toHaveLength(0);
  });

  it('宿主 DOM 重绘后解除对旧待观察 figure 的观察', () => {
    const observed = new Set<Element>();
    class NonFiringIntersectionObserver {
      disconnect() {
        observed.clear();
      }

      observe(target: Element) {
        observed.add(target);
      }

      unobserve(target: Element) {
        observed.delete(target);
      }
    }
    vi.stubGlobal('IntersectionObserver', NonFiringIntersectionObserver);
    const { port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    decorator.decorate(root, { streaming: false });
    const oldFigure = must(root.querySelector('figure'));
    expect(observed.size).toBe(1);

    root.innerHTML = renderChatMarkdown(flowSource('b'));
    decorator.decorate(root, { streaming: false });

    expect(observed.has(oldFigure)).toBe(false);
    expect(observed.size).toBe(1);
    decorator.dispose();
    expect(observed.size).toBe(0);
  });

  it('流式期间主题变化不触发渲染，结束帧再按新主题渲染', async () => {
    const { calls, port } = createPort();
    const decorator = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));

    decorator.decorate(root, { streaming: true });
    expect(calls).toHaveLength(0);
    document.documentElement.classList.add('dark');
    await new Promise((resolve) => setTimeout(resolve, 0));
    expect(calls).toHaveLength(0);

    decorator.decorate(root, { streaming: false });
    await vi.waitFor(() => expect(calls).toHaveLength(1));
    expect(calls[0]?.theme.mode).toBe('dark');
    decorator.dispose();
  });

  it('装饰器重建复用已完成 DOM 时重新绑定工具条且同主题变化不重绘', async () => {
    const { calls, port } = createPort();
    const first = createMarkdownDecorator({ mermaidPort: port });
    const root = createRoot(flowSource('a'));
    first.decorate(root, { streaming: false });
    const figure = must(root.querySelector('figure'));
    await vi.waitFor(() => expect(stateOf(figure)).toBe('done'));
    expect(calls).toHaveLength(1);
    first.dispose();

    const copyText = vi.fn().mockResolvedValue(undefined);
    const secondPort = createPort();
    const second = createMarkdownDecorator({
      copyText,
      mermaidPort: secondPort.port,
    });
    second.decorate(root, { streaming: false });
    expect(secondPort.calls).toHaveLength(0);

    must(copyOf(figure)).click();
    await vi.waitFor(() =>
      expect(copyText).toHaveBeenCalledWith(
        expect.stringContaining('flowchart TD'),
      ),
    );

    const style = document.createElement('style');
    document.head.append(style);
    try {
      await new Promise((resolve) => setTimeout(resolve, 0));
      expect(secondPort.calls).toHaveLength(0);
    } finally {
      style.remove();
    }
    second.dispose();
  });
});
