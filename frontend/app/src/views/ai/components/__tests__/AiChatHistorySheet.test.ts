import type { AiSessionSummaryItem } from '@mud/contracts/ai';

import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatHistorySheet from '../AiChatHistorySheet.vue';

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

const baseProps: {
  emptyDescription: string;
  error?: null | string;
  hasMore: boolean;
  loading: boolean;
  modelValue: boolean;
  scopeLabel: (item: AiSessionSummaryItem) => string;
  sessions: AiSessionSummaryItem[];
  visibleSessions: AiSessionSummaryItem[];
} = {
  emptyDescription: '暂无历史',
  hasMore: false,
  loading: false,
  modelValue: true,
  scopeLabel: () => '',
  sessions: [],
  visibleSessions: [],
};

let app: ReturnType<typeof createApp> | undefined;

function mount(props: Partial<typeof baseProps> = {}) {
  const root = document.createElement('div');
  document.body.append(root);
  const events = {
    loadMore: vi.fn(),
    remove: vi.fn(),
    retry: vi.fn(),
    select: vi.fn(),
  };
  app = createApp({
    render: () =>
      h(AiChatHistorySheet, {
        ...baseProps,
        ...props,
        onLoadMore: events.loadMore,
        onRemove: events.remove,
        onRetry: events.retry,
        onSelect: events.select,
      }),
  });
  app.mount(root);
  return { events, root };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatHistorySheet', () => {
  it('加载失败时展示错误与重试入口', () => {
    const { events, root } = mount({ error: '网络异常', sessions: [] });
    expect(root.querySelector('.ai-history__error')?.textContent).toContain(
      '网络异常',
    );
    root.querySelector('.ai-history__retry')?.dispatchEvent(new Event('click'));
    expect(events.retry).toHaveBeenCalled();
  });

  it('空列表展示空态文案', () => {
    const { root } = mount({ emptyDescription: '还没有历史会话记录' });
    expect(root.textContent).toContain('还没有历史会话');
    expect(root.textContent).toContain('还没有历史会话记录');
  });

  it('会话行抛出选择、删除并展示作用域标签', () => {
    const item = {
      agentId: null,
      lastMessageAt: '2026-08-01T10:00:00',
      modelKey: 'm1',
      scopeKind: null,
      sessionId: 's1',
      title: '请假咨询',
      turnCount: 3,
    } as unknown as AiSessionSummaryItem;
    const { events, root } = mount({
      scopeLabel: (row) => (row.scopeKind === 'knowledge' ? '知识库' : ''),
      sessions: [item],
      visibleSessions: [item],
    });
    const rowBtn = root.querySelector('.ai-history__item') as HTMLButtonElement;
    expect(rowBtn.textContent).toContain('请假咨询');
    expect(rowBtn.textContent).toContain('3 轮');
    rowBtn.dispatchEvent(new Event('click'));
    expect(events.select).toHaveBeenCalledWith(item);

    const del = root.querySelector('.ai-history__del') as HTMLButtonElement;
    expect(del.getAttribute('aria-label')).toBe('删除会话 请假咨询');
    del.dispatchEvent(new Event('click'));
    expect(events.remove).toHaveBeenCalledWith(item);
  });

  it('标题缺失回落新会话；加载中与有更多分别展示对应控件', () => {
    const item = {
      lastMessageAt: '',
      sessionId: 's2',
      title: '',
      turnCount: 0,
    } as unknown as AiSessionSummaryItem;
    const { events, root } = mount({
      hasMore: true,
      loading: true,
      sessions: [item],
      visibleSessions: [item],
    });
    expect(root.querySelector('.ai-history__title')?.textContent).toBe(
      '新会话',
    );
    expect(root.querySelector('.ai-history__loading')?.textContent).toContain(
      '加载中',
    );
    root.querySelector('.ai-history__more')?.dispatchEvent(new Event('click'));
    expect(events.loadMore).toHaveBeenCalled();
  });
});
