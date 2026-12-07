import { flushPromises, mount } from '@vue/test-utils';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const state = vi.hoisted(() => ({
  calls: 0,
  sources: [] as string[],
}));

vi.mock('../core/mermaid/index.js', async (importOriginal) => {
  const actual =
    await importOriginal<typeof import('../core/mermaid/index.js')>();
  return {
    ...actual,
    createMermaidPort: () => ({
      render: async (source: string) => {
        state.calls += 1;
        state.sources.push(source);
        return '<svg class="diagram"><text>ok</text></svg>';
      },
    }),
  };
});

const { default: MarkdownContent } = await import(
  '../vue/MarkdownContent.vue'
);

/** happy-dom 的 IntersectionObserver 不回调，这里替换为同步命中桩。 */
class ImmediateIntersectionObserver {
  private readonly callback: IntersectionObserverCallback;

  constructor(callback: IntersectionObserverCallback) {
    this.callback = callback;
  }

  disconnect() {}

  observe(target: Element) {
    this.callback(
      [{ isIntersecting: true, target } as IntersectionObserverEntry],
      this as unknown as IntersectionObserver,
    );
  }

  unobserve() {}
}

const MERMAID = '```mermaid\nflowchart TD\n  A --> B\n```';

beforeEach(() => {
  state.calls = 0;
  state.sources.length = 0;
  vi.stubGlobal('IntersectionObserver', ImmediateIntersectionObserver);
});

afterEach(() => {
  vi.unstubAllGlobals();
  document.body.innerHTML = '';
});

describe('MarkdownContent', () => {
  it('渲染 mermaid 占位并在挂载后替换为 SVG', async () => {
    const wrapper = mount(MarkdownContent, {
      attachTo: document.body,
      props: { content: MERMAID },
    });

    await flushPromises();

    expect(state.calls).toBe(1);
    expect(wrapper.find('.mud-md-mermaid-canvas').html()).toContain('<svg');
    expect(wrapper.find('.mud-md-mermaid-source').attributes('hidden')).toBe(
      '',
    );
    wrapper.unmount();
  });

  it('streaming 期间不渲染，结束后只渲染一次', async () => {
    const wrapper = mount(MarkdownContent, {
      attachTo: document.body,
      props: { content: MERMAID, streaming: true },
    });

    await flushPromises();
    expect(state.calls).toBe(0);

    await wrapper.setProps({ streaming: false });
    await flushPromises();

    expect(state.calls).toBe(1);
    wrapper.unmount();
  });

  it('mermaid=false 时保持普通代码块', async () => {
    const wrapper = mount(MarkdownContent, {
      attachTo: document.body,
      props: { content: MERMAID, mermaid: false },
    });

    await flushPromises();

    expect(state.calls).toBe(0);
    expect(wrapper.find('figure.mud-md-mermaid').exists()).toBe(false);
    wrapper.unmount();
  });

  it('围栏未闭合且流式结束时不渲染，标记 truncated', async () => {
    const wrapper = mount(MarkdownContent, {
      attachTo: document.body,
      props: { content: '```mermaid\nflowchart TD\n  A --> B' },
    });

    await flushPromises();

    expect(state.calls).toBe(0);
    expect(
      wrapper.find('figure.mud-md-mermaid').attributes('data-mermaid-state'),
    ).toBe('truncated');
    wrapper.unmount();
  });
});
