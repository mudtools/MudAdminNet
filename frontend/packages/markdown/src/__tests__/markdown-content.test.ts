import type { AiChatCitation } from '@mud/contracts/ai';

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

const { default: MarkdownContent } = await import('../vue/MarkdownContent.vue');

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

  it('citations 到达后把正文 [k] 渲染为角标并可点击上报', async () => {
    const wrapper = mount(MarkdownContent, {
      attachTo: document.body,
      props: { content: '据[1]规定' },
    });
    await flushPromises();
    expect(wrapper.findAll('.mud-md-cite')).toHaveLength(0);

    await wrapper.setProps({
      citations: [{ chunkId: 'c1' }] as unknown as AiChatCitation[],
    });
    await flushPromises();

    expect(wrapper.findAll('.mud-md-cite')).toHaveLength(1);
    await wrapper.find('.mud-md-cite').trigger('click');
    expect(wrapper.emitted('citationClick')?.[0]).toEqual([1]);
    wrapper.unmount();
  });

  it('citations 收缩时还原多余角标，不残留旧编号', async () => {
    const wrapper = mount(MarkdownContent, {
      attachTo: document.body,
      props: {
        content: '[1][2][3]',
        citations: [
          { chunkId: 'a' },
          { chunkId: 'b' },
        ] as unknown as AiChatCitation[],
      },
    });
    await flushPromises();
    expect(wrapper.findAll('.mud-md-cite')).toHaveLength(2);

    await wrapper.setProps({
      citations: [{ chunkId: 'a' }] as unknown as AiChatCitation[],
    });
    await flushPromises();

    expect(wrapper.findAll('.mud-md-cite')).toHaveLength(1);
    expect(wrapper.text()).toContain('[2]');
    wrapper.unmount();
  });

  it('无序、有序与嵌套列表显式声明 list-style-type，覆盖全局重置', async () => {
    const reset = document.createElement('style');
    reset.textContent = 'ul, ol { list-style-type: none; }';
    document.head.append(reset);
    try {
      const wrapper = mount(MarkdownContent, {
        attachTo: document.body,
        props: {
          content:
            '- 无序一\n- 无序二\n  - 嵌套项\n\n1. 有序一\n2. 有序二\n   - 有序下嵌套',
        },
      });
      await flushPromises();

      const uls = wrapper.findAll('ul');
      const outerUl = uls.at(0);
      const nestedUl = uls.at(1);
      const olNestedUl = uls.at(2);
      if (!outerUl || !nestedUl || !olNestedUl) {
        throw new Error('未渲染预期的外层与嵌套无序列表');
      }
      const ol = wrapper.find('ol');
      expect(getComputedStyle(outerUl.element).listStyleType).toBe('disc');
      expect(getComputedStyle(nestedUl.element).listStyleType).toBe('circle');
      expect(getComputedStyle(olNestedUl.element).listStyleType).toBe('circle');
      expect(getComputedStyle(ol.element).listStyleType).toBe('decimal');
      wrapper.unmount();
    } finally {
      reset.remove();
    }
  });
});
