import type {
  AiAgentModelParameters,
  AiChatAttachment,
  AiChatCitation,
} from '@mud/contracts/ai';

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
  // MudSheet 用 Vant Popup 承载底部弹层：测试里等价为「show 时渲染默认插槽」
  Popup: defineComponent({
    props: { show: { type: Boolean, default: false } },
    emits: ['update:show'],
    setup(props: { show: boolean }, { slots }) {
      return () =>
        props.show
          ? h('div', { class: 'mud-sheet-stub' }, slots.default?.())
          : null;
    },
  }),
  showImagePreview: vi.fn(),
  showToast: vi.fn(),
}));

vi.mock('@mud/markdown/vue', () => ({
  MarkdownContent: defineComponent({
    // citationLabel 是真实组件透传给装饰器的角标可读名称，测试需声明以免属性穿透告警
    props: ['citationLabel', 'citations', 'content', 'mermaid', 'streaming'],
    emits: ['citationClick'],
    setup(
      props: {
        citationLabel?: (index: number) => string;
        citations?: AiChatCitation[];
        content: string;
        mermaid?: boolean;
        streaming?: boolean;
      },
      { emit },
    ) {
      return () =>
        h(
          'div',
          {
            class: 'md-content',
            'data-mermaid': String(props.mermaid),
            'data-streaming': String(props.streaming),
          },
          [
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
          ],
        );
    },
  }),
}));

const baseProps: {
  attachmentUrl: (ossId: string) => string | undefined;
  canSaveDocument: boolean;
  debugSampling?: boolean;
  effectiveParameters?: AiAgentModelParameters | null;
  inKnowledgeScope: boolean;
  knowledgeScopeName: string;
  messages: any[];
  pendingFor?: (messageId: string) => boolean;
  reasoningOpenFor: (bubble: any) => boolean;
  recommendedQuestions: string[];
  resolveModelName?: (modelKey?: null | string) => string;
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

  it('思考过程展开后走 Markdown 渲染：关闭 Mermaid、不带正文引用', async () => {
    const bubble = {
      citations: [
        {
          chunkId: 'c1',
          chunkNo: 1,
          documentId: 'd1',
          fileName: '制度.txt',
          knowledgeId: 'k1',
          knowledgeName: '规章',
          score: 0.9,
          snippet: '片段',
        },
      ],
      content: '正文[1]',
      id: 'b1',
      reasoning: '- 先分析[1]',
      role: 'assistant',
    };
    const { root } = await mount({
      messages: [bubble],
      reasoningOpenFor: () => true,
      streaming: false,
    });
    await vi.waitFor(() =>
      expect(root.querySelectorAll('.md-content')).toHaveLength(2),
    );
    const reasoningMd = root
      .querySelector('.ai-reasoning__text')
      ?.querySelector('.md-content');
    const bodyMd = root.querySelector('.ai-bubble__body > .md-content');
    expect(reasoningMd?.textContent).toContain('- 先分析[1]');
    expect(reasoningMd?.getAttribute('data-mermaid')).toBe('false');
    expect(reasoningMd?.querySelectorAll('.md-cite-stub')).toHaveLength(0);
    expect(bodyMd?.querySelectorAll('.md-cite-stub')).toHaveLength(1);
  });

  it('已完成的助手消息常驻操作区：复制/赞/踩/更多按序展示，赞即提交', async () => {
    const user = { attachments: [], content: '提问', id: 'u1', role: 'user' };
    const assistant = {
      content: '回答',
      id: 'a1',
      modelKey: 'gpt-x',
      role: 'assistant',
      seq: 1,
    };
    const handlers = {
      onCopy: vi.fn(),
      onFeedback: vi.fn(),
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
      '点赞',
      '点踩',
      '更多操作',
    ]);
    must(assistantBtns[0]).dispatchEvent(new Event('click'));
    expect(handlers.onCopy).toHaveBeenCalledWith(assistant);

    // 点赞单击即提交 good；再次点击取消（由上层 DELETE）
    must(assistantBtns[1]).dispatchEvent(new Event('click'));
    expect(handlers.onFeedback).toHaveBeenLastCalledWith('a1', {
      rating: 'good',
      reasonTags: [],
      comment: null,
    });

    // 元信息行常驻：模型名 + 相对时间；无 seq 的未完成消息不渲染操作区
    expect(
      must(bubbles[1]).querySelector('.ai-bubble__meta')?.textContent,
    ).toContain('gpt-x');
  });

  it('未落库（无 seq）的助手消息不出现反馈/更多，仅保留内容', async () => {
    const assistant = { content: '回答中', id: 'a1', role: 'assistant' };
    const { root } = await mount({ messages: [assistant] });
    const bubble = must(root.querySelector('.ai-bubble'));
    expect(bubble.querySelector('.ai-bubble__actions')).toBeNull();
    expect(bubble.querySelector('.ai-bubble__meta')).toBeNull();
  });

  it('点踩：首次点击只展开浮层，提交才带原因/备注落库，取消不落库', async () => {
    const assistant = { content: '回答', id: 'a1', role: 'assistant', seq: 1 };
    const handlers = { onFeedback: vi.fn() };
    const { root } = await mount({ messages: [assistant] }, handlers);
    const dislike = must(root.querySelector('[aria-label="点踩"]'));
    dislike.dispatchEvent(new Event('click'));
    await nextTick();

    // 单击只是选中态：浮层出现，尚未产生任何提交
    expect(handlers.onFeedback).not.toHaveBeenCalled();
    const panel = must(root.querySelector('.ai-feedback'));
    expect(
      must(panel.querySelector('[role="group"]')).getAttribute('aria-label'),
    ).toBe('哪里不满意？');

    const tags = [...panel.querySelectorAll('[role="checkbox"]')];
    expect(tags.map((tag) => tag.textContent?.trim())).toEqual([
      '内容错误',
      '答非所问',
      '回答不完整',
      '信息过时',
      '引用不匹配',
      '其他',
    ]);
    must(tags[0]).dispatchEvent(new Event('click'));
    const comment = must(
      panel.querySelector('textarea'),
    ) as HTMLTextAreaElement;
    comment.value = '  事实有误  ';
    comment.dispatchEvent(new Event('input'));
    await nextTick();

    const submit = must(
      [...panel.querySelectorAll('button')].find(
        (btn) => btn.textContent?.trim() === '提交反馈',
      ),
    );
    submit.dispatchEvent(new Event('click'));
    await nextTick();
    expect(handlers.onFeedback).toHaveBeenCalledWith('a1', {
      rating: 'bad',
      reasonTags: ['incorrect'],
      comment: '事实有误',
    });
    expect(root.querySelector('.ai-feedback')).toBeNull();
  });

  it('点踩浮层取消后不产生反馈；编辑态再踩提交纯 bad', async () => {
    const assistant = { content: '回答', id: 'a1', role: 'assistant', seq: 1 };
    const handlers = { onFeedback: vi.fn() };
    const { root } = await mount({ messages: [assistant] }, handlers);
    const dislike = must(root.querySelector('[aria-label="点踩"]'));

    dislike.dispatchEvent(new Event('click'));
    await nextTick();
    const cancel = must(
      [
        ...must(root.querySelector('.ai-feedback')).querySelectorAll('button'),
      ].find((btn) => btn.textContent?.trim() === '取消'),
    );
    cancel.dispatchEvent(new Event('click'));
    expect(handlers.onFeedback).not.toHaveBeenCalled();

    dislike.dispatchEvent(new Event('click'));
    await nextTick();
    dislike.dispatchEvent(new Event('click'));
    expect(handlers.onFeedback).toHaveBeenCalledWith('a1', {
      rating: 'bad',
      reasonTags: [],
      comment: null,
    });
  });

  it('已提交同评级再次点击 = 取消反馈（clearFeedback）', async () => {
    const liked = {
      content: '回答',
      feedback: { rating: 'good', reasonTags: [], comment: null },
      id: 'a1',
      role: 'assistant',
      seq: 1,
    };
    const onClearFeedback = vi.fn();
    const { root } = await mount({ messages: [liked] }, { onClearFeedback });
    must(root.querySelector('[aria-label="取消点赞"]')).dispatchEvent(
      new Event('click'),
    );
    expect(onClearFeedback).toHaveBeenCalledWith('a1');
  });

  it('更多菜单按条件渲染：保存/重新生成/详情/复制引用', async () => {
    const citation: AiChatCitation = {
      chunkId: 'c1',
      documentId: 7,
      fileName: '制度.pdf',
      knowledgeId: 3,
      snippet: '片段',
    } as unknown as AiChatCitation;
    const assistant = {
      citations: [citation],
      content: '回答',
      id: 'a1',
      modelKey: 'gpt-x',
      role: 'assistant',
      seq: 1,
    };
    const handlers = { onRegenerate: vi.fn(), onSaveDocument: vi.fn() };
    const { root } = await mount(
      { canSaveDocument: true, messages: [assistant] },
      handlers,
    );
    must(root.querySelector('[aria-label="更多操作"]')).dispatchEvent(
      new Event('click'),
    );
    await nextTick();

    const items = [
      ...must(root.querySelector('.ai-menu')).querySelectorAll(
        '.ai-menu__item',
      ),
    ];
    expect(items.map((item) => item.textContent?.trim())).toEqual([
      '复制引用',
      '存为文档',
      '重新生成',
      '查看消息详情',
    ]);
    must(
      items.find((item) => item.textContent?.trim() === '存为文档'),
    ).dispatchEvent(new Event('click'));
    await nextTick();
    expect(handlers.onSaveDocument).toHaveBeenCalledWith(assistant);
    expect(root.querySelector('.ai-menu')).toBeNull();

    must(root.querySelector('[aria-label="更多操作"]')).dispatchEvent(
      new Event('click'),
    );
    await nextTick();
    must(
      [
        ...must(root.querySelector('.ai-menu')).querySelectorAll(
          '.ai-menu__item',
        ),
      ].find((item) => item.textContent?.trim() === '重新生成'),
    ).dispatchEvent(new Event('click'));
    await nextTick();
    expect(handlers.onRegenerate).toHaveBeenCalled();
    expect(root.querySelector('.ai-menu')).toBeNull();
  });

  it('无可用元信息的历史消息不出现「更多」，元信息整行隐藏', async () => {
    const first = { content: '旧回答', id: 'a1', role: 'assistant', seq: 1 };
    const last = { content: '新回答', id: 'a2', role: 'assistant', seq: 2 };
    const { root } = await mount({
      canSaveDocument: false,
      messages: [first, last],
    });
    const bubbles = [...root.querySelectorAll('.ai-bubble')];
    expect(must(bubbles[0]).querySelector('.ai-bubble__meta-row')).toBeNull();
    // 无引用/无正文权限/无元信息 → 菜单为空，「更多」不渲染
    expect(
      must(bubbles[0]).querySelector('[aria-label="更多操作"]'),
    ).toBeNull();
    expect(
      must(bubbles[0]).querySelector('[aria-label="重新生成回答"]'),
    ).toBeNull();
    // 最后一条仍保留重新生成入口
    expect(
      must(bubbles[1]).querySelector('[aria-label="更多操作"]'),
    ).not.toBeNull();
  });

  it('点击元信息打开详情弹层：模型/降级/时间/Token/耗时/采样参数', async () => {
    const assistant = {
      completedAt: new Date().toISOString(),
      content: '回答',
      degradedFrom: 'gpt-y',
      durationMs: 1500,
      id: 'a1',
      inputTokens: 120,
      modelKey: 'gpt-x',
      outputTokens: 80,
      role: 'assistant',
      seq: 1,
    };
    const { root } = await mount({
      debugSampling: true,
      effectiveParameters: { temperature: 0.2, topP: 0.9 },
      messages: [assistant],
      resolveModelName: (key) =>
        key === 'gpt-x' ? 'GPT X' : key === 'gpt-y' ? 'GPT Y' : (key ?? ''),
    });
    const meta = must(root.querySelector('.ai-bubble__meta'));
    expect(meta.textContent).toContain('GPT X');
    expect(meta.textContent).toContain('降级');
    meta.dispatchEvent(new Event('click'));
    await nextTick();

    const detail = must(root.querySelector('.ai-detail'));
    const text = detail.textContent ?? '';
    expect(text).toContain('GPT X');
    expect(text).toContain('已从 GPT Y 降级为 GPT X');
    expect(text).toContain('输入 Token');
    expect(text).toContain('120');
    expect(text).toContain('输出 Token');
    expect(text).toContain('80');
    expect(text).toContain('总 Token');
    expect(text).toContain('200');
    expect(text).toContain('耗时');
    expect(text).toContain('1.50 s');
    expect(text).toContain('温度');
    expect(text).toContain('0.2');
    expect(text).toContain('Top P');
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
