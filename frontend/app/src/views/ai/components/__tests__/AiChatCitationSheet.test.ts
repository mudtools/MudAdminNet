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
  fileName: '制度.pdf',
  knowledgeId: 3,
  knowledgeName: '公司制度',
  snippet: '年假为十天',
} as unknown as AiChatCitation;

let app: ReturnType<typeof createApp> | undefined;

function mount(canReadKnowledge: boolean) {
  const root = document.createElement('div');
  document.body.append(root);
  const events = { copy: vi.fn(), openSource: vi.fn() };
  app = createApp({
    render: () =>
      h(AiChatCitationSheet, {
        canReadKnowledge,
        citation,
        modelValue: true,
        onCopy: events.copy,
        onOpenSource: events.openSource,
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

describe('AiChatCitationSheet', () => {
  it('展示来源信息与片段，复制与查看原文分别抛事件', () => {
    const { events, root } = mount(true);
    expect(
      root.querySelector('.ai-citation-detail__meta')?.textContent?.trim(),
    ).toBe('公司制度 · 制度.pdf · 第 2 段');
    expect(
      root.querySelector('.ai-citation-detail__snippet')?.textContent,
    ).toBe('年假为十天');

    const [openSource, copy] = [
      ...root.querySelectorAll('.ai-citation-detail__copy'),
    ] as HTMLButtonElement[];
    must(openSource).dispatchEvent(new Event('click'));
    must(copy).dispatchEvent(new Event('click'));
    expect(events.openSource).toHaveBeenCalled();
    expect(events.copy).toHaveBeenCalled();
  });

  it('无原文读取权限时隐藏查看原文', () => {
    const { events, root } = mount(false);
    expect(root.textContent).not.toContain('查看原文');
    root
      .querySelector('.ai-citation-detail__copy')
      ?.dispatchEvent(new Event('click'));
    expect(events.copy).toHaveBeenCalled();
  });
});
