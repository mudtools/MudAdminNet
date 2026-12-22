import type { AiChatCitation } from '@mud/contracts/ai';

import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatCitationSheet from '../AiChatCitationSheet.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
  Popup: defineComponent({
    props: ['show'],
    setup(props: { show: boolean }, { slots }) {
      return () =>
        props.show ? h('div', { class: 'popup' }, slots.default?.()) : null;
    },
  }),
}));

const citation = {
  chunkId: 'c1',
  chunkNo: 2,
  documentId: 7,
  endPosition: 9,
  fileName: '制度.pdf',
  highlightRanges: [{ end: 2, start: 0 }],
  knowledgeId: 3,
  knowledgeName: '公司制度',
  page: 5,
  score: 0.823456,
  snippet: '年假为十天',
  startPosition: 4,
} as unknown as AiChatCitation;

let app: ReturnType<typeof createApp> | undefined;

type MountOptions = {
  canReadKnowledge?: boolean;
  citation?: AiChatCitation | null;
  loadBlob?: (citation: AiChatCitation) => Promise<Blob>;
};

function mount(options: MountOptions = {}) {
  const root = document.createElement('div');
  document.body.append(root);
  const events = { copy: vi.fn(), openSource: vi.fn() };
  app = createApp({
    render: () =>
      h(AiChatCitationSheet, {
        canReadKnowledge: options.canReadKnowledge ?? true,
        citation: options.citation === undefined ? citation : options.citation,
        loadBlob: options.loadBlob,
        modelValue: true,
        onCopy: events.copy,
        onOpenSource: events.openSource,
      }),
  });
  app.mount(root);
  return { events, root };
}

/** 从操作区按文案找按钮，避免依赖按钮顺序 */
function findActionButton(root: HTMLElement, text: string) {
  return [
    ...root.querySelectorAll<HTMLButtonElement>('.ai-citation-detail__copy'),
  ].find((btn) => btn.textContent?.includes(text));
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatCitationSheet', () => {
  it('展示来源信息、片段高亮与相关度/位置，按钮抛对应事件', () => {
    const { events, root } = mount();
    expect(
      root.querySelector('.ai-citation-detail__meta')?.textContent?.trim(),
    ).toBe('公司制度 · 制度.pdf · 第 2 段');
    const snippet = must(root.querySelector('.ai-citation-detail__snippet'));
    expect(snippet.textContent).toBe('年假为十天');
    expect(snippet.querySelector('mark')?.textContent).toBe('年假');
    const info = must(root.querySelector('.ai-citation-detail__info'));
    expect(info.textContent).toContain('原始相关度 0.8235');
    expect(info.textContent).toContain('第 5 页');

    must(findActionButton(root, '查看原文')).dispatchEvent(new Event('click'));
    must(findActionButton(root, '复制片段')).dispatchEvent(new Event('click'));
    expect(events.openSource).toHaveBeenCalled();
    expect(events.copy).toHaveBeenCalled();
    // 未注入 loadBlob 时不出现打开原文入口
    expect(root.textContent).not.toContain('打开原文');
  });

  it('有文档编码时与来源信息同排展示', () => {
    const { root } = mount({
      citation: { ...citation, documentCode: 'DOC-2026-001' } as AiChatCitation,
    });
    expect(
      root.querySelector('.ai-citation-detail__meta')?.textContent?.trim(),
    ).toBe('DOC-2026-001 · 公司制度 · 制度.pdf · 第 2 段');
  });

  it('无原文读取权限时隐藏查看原文与打开原文', () => {
    const { events, root } = mount({
      canReadKnowledge: false,
      loadBlob: async () => new Blob(['x']),
    });
    expect(root.textContent).not.toContain('查看原文');
    expect(root.textContent).not.toContain('打开原文');
    root
      .querySelector('.ai-citation-detail__copy')
      ?.dispatchEvent(new Event('click'));
    expect(events.copy).toHaveBeenCalled();
  });

  it('文本类点击打开原文拉取全文并展开区间高亮，再次点击收起', async () => {
    const loadBlob = vi.fn(
      async () =>
        new Blob(['前缀文字年假为十天后缀内容'], { type: 'text/plain' }),
    );
    const textCitation = {
      ...citation,
      fileName: '制度.txt',
    } as AiChatCitation;
    const { root } = mount({ citation: textCitation, loadBlob });
    const btn = must(findActionButton(root, '打开原文'));
    btn.dispatchEvent(new Event('click'));

    await vi.waitFor(() =>
      expect(root.querySelector('.ai-citation-detail__source')).not.toBeNull(),
    );
    expect(loadBlob).toHaveBeenCalledWith(textCitation);
    const text = must(root.querySelector('.ai-citation-detail__source-text'));
    expect(text.textContent).toBe('前缀文字年假为十天后缀内容');
    expect(text.querySelector('mark')?.textContent).toBe('年假为十天');

    btn.dispatchEvent(new Event('click'));
    await vi.waitFor(() =>
      expect(root.querySelector('.ai-citation-detail__source')).toBeNull(),
    );
  });

  it('非文本类点击打开原文走系统下载', async () => {
    const createObjectURL = vi
      .spyOn(URL, 'createObjectURL')
      .mockReturnValue('blob:mock');
    const revokeObjectURL = vi
      .spyOn(URL, 'revokeObjectURL')
      .mockImplementation(() => undefined);
    const clickSpy = vi
      .spyOn(HTMLAnchorElement.prototype, 'click')
      .mockImplementation(() => undefined);
    const loadBlob = vi.fn(async () => new Blob([new Uint8Array([1])]));
    const { root } = mount({ loadBlob });
    const btn = must(findActionButton(root, '打开原文'));
    btn.dispatchEvent(new Event('click'));

    await vi.waitFor(() => expect(clickSpy).toHaveBeenCalled());
    expect(loadBlob).toHaveBeenCalledTimes(1);
    expect(createObjectURL).toHaveBeenCalled();
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:mock');
    clickSpy.mockRestore();
    createObjectURL.mockRestore();
    revokeObjectURL.mockRestore();
  });

  it('原文加载失败时提示重试', async () => {
    const loadBlob = vi.fn(async () => {
      throw new Error('网络不可用');
    });
    const { root } = mount({ loadBlob });
    const btn = must(findActionButton(root, '打开原文'));
    btn.dispatchEvent(new Event('click'));

    await vi.waitFor(() =>
      expect(root.textContent).toContain('原文加载失败，请稍后重试'),
    );
  });
});
