import type { AiChatAttachment, AiChatCitation } from '@mud/contracts/ai';

import { createApp, defineComponent, h, nextTick, ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatMessageArea from '../AiChatMessageArea.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
  showImagePreview: vi.fn(),
}));

vi.mock('@mud/markdown/vue', () => ({
  MarkdownContent: defineComponent({
    // citationLabel 是真实组件透传给装饰器的角标可读名称，测试需声明以免属性穿透告警
    props: ['citationLabel', 'citations', 'content'],
    emits: ['citationClick'],
    setup(
      props: {
        citationLabel?: (index: number) => string;
        citations?: AiChatCitation[];
        content: string;
      },
      { emit },
    ) {
      return () =>
        h('div', { class: 'md-content' }, [
          props.content,
          // 真实装饰器只在命中 [k] 时渲染角标，这里按引用数量等价模拟
          ...(props.citations ?? []).map((_, index) =>
            h(
              'button',
              {
                'aria-label': props.citationLabel?.(index + 1),
                class: 'md-cite-stub',
                onClick: () => emit('citationClick', index + 1),
              },
              `[${index + 1}]`,
            ),
          ),
        ]);
    },
  }),
}));

const baseProps: {
  attachmentUrl: (ossId: string) => string | undefined;
  canSaveDocument: boolean;
  inKnowledgeScope: boolean;
  knowledgeScopeName: string;
  messages: any[];
  reasoningOpenFor: (bubble: any) => boolean;
  recommendedQuestions: string[];
  streaming: boolean;
  welcomeQuestions: string[];
  welcomeScript: string;
} = {
  attachmentUrl: () => undefined,
  canSaveDocument: false,
  inKnowledgeScope: false,
  knowledgeScopeName: '',
  messages: [],
  recommendedQuestions: [],
  reasoningOpenFor: () => false,
  streaming: false,
  welcomeQuestions: [],
  welcomeScript: '',
};

let app: ReturnType<typeof createApp> | undefined;

async function mount(
  props: Partial<typeof baseProps> = {},
  handlers: Record<string, (...args: any[]) => void> = {},
) {
  const root = document.createElement('div');
  document.body.append(root);
  const area = ref<Record<string, any>>();
  app = createApp({
    setup() {
      return () =>
        h(AiChatMessageArea, {
          ref: area,
          ...baseProps,
          ...props,
          ...handlers,
        });
    },
  });
  app.mount(root);
  await nextTick();
  return { area, root };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatMessageArea', () => {
  it('空消息展示欢迎语与至多四个快捷问题', async () => {
    const quickSend = vi.fn();
    const { root } = await mount(
      {
        welcomeQuestions: ['一', '二', '三', '四', '五'],
        welcomeScript: '你好',
      },
      { onQuickSend: quickSend },
    );
    expect(root.querySelector('.ai-welcome__title')?.textContent?.trim()).toBe(
      '你好',
    );
    const items = [...root.querySelectorAll('.ai-quick__item')];
    expect(items.map((item) => item.textContent?.trim())).toEqual([
      '一',
      '二',
      '三',
      '四',
    ]);
    must(items[0]).dispatchEvent(new Event('click'));
    expect(quickSend).toHaveBeenCalledWith('一');
  });

  it('思考过程展开状态跟随外部状态并触发切换', async () => {
    const bubble = {
      content: '回答',
      id: 'b1',
      reasoning: '推理',
      role: 'assistant',
    };
    const toggle = vi.fn();
    const { root } = await mount(
      {
        messages: [bubble],
        reasoningOpenFor: () => false,
      },
      { onToggleReasoning: toggle },
    );
    const btn = root.querySelector('.ai-reasoning__toggle');
    expect(btn?.getAttribute('aria-expanded')).toBe('false');
    expect(root.querySelector('.ai-reasoning__text')).toBeNull();
    btn?.dispatchEvent(new Event('click'));
    expect(toggle).toHaveBeenCalledWith(bubble);
  });

  it('操作仅最后一条常显，角色标识区分助手与我，按钮抛对应事件', async () => {
    const user = { attachments: [], content: '提问', id: 'u1', role: 'user' };
    const assistant = { content: '回答', id: 'a1', role: 'assistant' };
    const handlers = {
      onCopy: vi.fn(),
      onRegenerate: vi.fn(),
      onSaveDocument: vi.fn(),
    };
    const { root } = await mount(
      {
        canSaveDocument: true,
        messages: [user, assistant],
      },
      handlers,
    );
    const bubbles = [...root.querySelectorAll('.ai-bubble')];
    expect(
      must(bubbles[0]).querySelector('.ai-bubble__role')?.textContent?.trim(),
    ).toBe('我');
    // 最后一条用户消息仍保留复制与编辑入口（即使其后已有助手回复）
    expect(
      [...must(bubbles[0]).querySelectorAll('.ai-bubble__btn')].map((btn) =>
        btn.getAttribute('aria-label'),
      ),
    ).toEqual(['复制提问', '编辑问题']);
    expect(
      must(bubbles[0]).querySelector('[aria-label="保存为文档"]'),
    ).toBeNull();

    expect(
      must(bubbles[1]).querySelector('.ai-bubble__role')?.textContent?.trim(),
    ).toBe('AI 助手');
    const assistantBtns = [
      ...must(bubbles[1]).querySelectorAll('.ai-bubble__btn'),
    ];
    expect(assistantBtns.map((btn) => btn.getAttribute('aria-label'))).toEqual([
      '复制回答',
      '保存为文档',
      '重新生成回答',
    ]);
    must(assistantBtns[0]).dispatchEvent(new Event('click'));
    must(assistantBtns[1]).dispatchEvent(new Event('click'));
    must(assistantBtns[2]).dispatchEvent(new Event('click'));
    expect(handlers.onCopy).toHaveBeenCalledWith(assistant);
    expect(handlers.onSaveDocument).toHaveBeenCalledWith(assistant);
    expect(handlers.onRegenerate).toHaveBeenCalled();
  });

  it('仅最后一条用户消息可编辑（助手回复后仍可编辑），保存后抛 editResend', async () => {
    const user1 = { content: '第一问', id: 'u1', role: 'user' };
    const user2 = { content: '第二问', id: 'u2', role: 'user' };
    const assistant = { content: '回答', id: 'a1', role: 'assistant' };
    const handlers = { onEditResend: vi.fn() };
    const { root } = await mount(
      { messages: [user1, user2, assistant] },
      handlers,
    );
    const bubbles = [...root.querySelectorAll('.ai-bubble')];
    expect(
      must(bubbles[0]).querySelector('[aria-label="编辑问题"]'),
    ).toBeNull();

    must(
      must(bubbles[1]).querySelector('[aria-label="编辑问题"]'),
    ).dispatchEvent(new Event('click'));
    await nextTick();
    const textarea = must(
      must(bubbles[1]).querySelector('.ai-bubble__edit'),
    ) as HTMLTextAreaElement;
    expect(textarea.value).toBe('第二问');

    textarea.value = '改写后的问题';
    textarea.dispatchEvent(new Event('input'));
    await nextTick();
    must(
      must(bubbles[1]).querySelector('.ai-bubble__btn--primary'),
    ).dispatchEvent(new Event('click'));
    expect(handlers.onEditResend).toHaveBeenCalledWith('u2', '改写后的问题');
  });

  it('流式中不展示编辑入口', async () => {
    const bubble = { content: '提问', id: 'u1', role: 'user' };
    const { root } = await mount({ messages: [bubble], streaming: true });
    expect(root.querySelector('[aria-label="编辑问题"]')).toBeNull();
  });

  it('流式输出中不展示重新生成；停止生成后有 stopped 文案', async () => {
    const bubble = {
      content: '回答',
      id: 'a1',
      role: 'assistant',
      stopped: true,
    };
    const { root } = await mount({ messages: [bubble], streaming: true });
    expect(root.querySelector('[aria-label="重新生成回答"]')).toBeNull();
    expect(root.textContent).toContain('已停止生成');
    expect(root.querySelector('.ai-messages')?.getAttribute('aria-live')).toBe(
      'off',
    );
  });

  it('引用与图片附件分别触发对应事件', async () => {
    const citation: AiChatCitation = {
      chunkId: 'c1',
      documentId: 7,
      fileName: '制度.pdf',
      knowledgeId: 3,
      snippet: '片段',
    } as unknown as AiChatCitation;
    const attachment: AiChatAttachment = {
      kind: 'image',
      name: '图',
      ossId: 'img-1',
    } as unknown as AiChatAttachment;
    const handlers = {
      onOpenCitation: vi.fn(),
      onPreviewAttachment: vi.fn(),
    };
    const { root } = await mount(
      {
        attachmentUrl: (ossId: string) => `https://x/${ossId}.png`,
        messages: [
          {
            attachments: [attachment],
            content: '看图',
            id: 'u1',
            role: 'user',
          },
          {
            citations: [citation],
            content: '回答',
            id: 'a1',
            role: 'assistant',
          },
        ],
      },
      handlers,
    );
    const img = root.querySelector('.ai-bubble__image');
    expect(img?.querySelector('img')?.getAttribute('src')).toBe(
      'https://x/img-1.png',
    );
    img?.dispatchEvent(new Event('click'));
    expect(handlers.onPreviewAttachment).toHaveBeenCalledWith(attachment);

    const citeBtn = root.querySelector('.ai-citation');
    expect(citeBtn?.textContent).toContain('引用：制度.pdf');
    citeBtn?.dispatchEvent(new Event('click'));
    expect(handlers.onOpenCitation).toHaveBeenCalledWith(citation);
  });

  it('角标点击按 1 基编号还原引用并抛 openCitation', async () => {
    const first: AiChatCitation = {
      chunkId: 'c1',
      documentId: 7,
      fileName: '制度.pdf',
      knowledgeId: 3,
      snippet: '片段一',
    } as unknown as AiChatCitation;
    const second: AiChatCitation = {
      chunkId: 'c2',
      documentId: 8,
      fileName: '手册.pdf',
      knowledgeId: 3,
      snippet: '片段二',
    } as unknown as AiChatCitation;
    const handlers = { onOpenCitation: vi.fn() };
    const { root } = await mount(
      {
        messages: [
          {
            citations: [first, second],
            content: '回答[1][2]',
            id: 'a1',
            role: 'assistant',
          },
        ],
      },
      handlers,
    );
    // MarkdownContent 是异步组件，等它解析完再断言角标
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.md-cite-stub')).toHaveLength(2),
    );
    const cites = [...root.querySelectorAll('.md-cite-stub')];
    expect(must(cites[0]).getAttribute('aria-label')).toBe('引用 1 · 制度.pdf');
    must(cites[1]).dispatchEvent(new Event('click'));
    expect(handlers.onOpenCitation).toHaveBeenCalledWith(second);
  });

  it('空片段引用不渲染可点击来源', async () => {
    const blank: AiChatCitation = {
      chunkId: 'c1',
      documentId: 7,
      fileName: '占位.pdf',
      knowledgeId: 3,
      snippet: '   ',
    } as unknown as AiChatCitation;
    const { root } = await mount(
      {
        messages: [
          {
            citations: [blank],
            content: '回答',
            id: 'a1',
            role: 'assistant',
          },
        ],
      },
      {},
    );
    expect(root.querySelector('.ai-citations')).toBeNull();
    expect(root.querySelector('.ai-citation')).toBeNull();
  });

  it('暴露的滚动方法：非强制时尊重用户上翻，强制时拉到底', async () => {
    const { area, root } = await mount();
    const el = root.querySelector('.ai-messages') as HTMLElement;
    Object.defineProperty(el, 'scrollHeight', {
      configurable: true,
      value: 500,
    });
    Object.defineProperty(el, 'clientHeight', {
      configurable: true,
      value: 100,
    });
    el.scrollTop = 0;
    expect(area.value?.isNearBottom()).toBe(false);
    await area.value?.scrollToBottom();
    expect(el.scrollTop).toBe(0);
    await area.value?.scrollToBottom(true);
    expect(el.scrollTop).toBe(500);
  });
});
