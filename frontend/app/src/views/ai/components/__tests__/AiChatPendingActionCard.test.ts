import type { AiPendingAction } from '@mud/contracts/ai';

import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatPendingActionCard from '../AiChatPendingActionCard.vue';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

vi.mock('@/adapters/mobile-ui', () => ({
  Icon: defineComponent({ render: () => null }),
}));

const action = {
  detailsJson: null,
  format: 'docx',
  id: '1',
  summary: '摘要内容',
  title: '发起请假',
} as AiPendingAction;

let app: ReturnType<typeof createApp> | undefined;

function mount(
  rows: { field: string; quote: string; value: string }[],
  busy = false,
  confirmLabel = '确认发起',
) {
  const root = document.createElement('div');
  document.body.append(root);
  const events = { cancel: vi.fn(), confirm: vi.fn() };
  app = createApp({
    render: () =>
      h(AiChatPendingActionCard, {
        action,
        busy,
        confirmLabel,
        rows,
        onCancel: events.cancel,
        onConfirm: events.confirm,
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

describe('AiChatPendingActionCard', () => {
  it('渲染标题、摘要与核对行，引用原话加引号箭头', () => {
    const { root } = mount([
      { field: '天数', quote: '请三天假', value: '3' },
      { field: '事由', quote: '', value: '家中有事' },
    ]);
    expect(root.querySelector('.ai-pending__title')?.textContent).toBe(
      '发起请假',
    );
    expect(root.querySelector('.ai-pending__summary')?.textContent).toBe(
      '摘要内容',
    );
    const items = [...root.querySelectorAll('.ai-pending__rows li')];
    expect(must(items[0]).textContent).toContain('“请三天假”→3');
    expect(must(items[1]).textContent).toBe('事由家中有事');
  });

  it('无核对行时不渲染列表', () => {
    const { root } = mount([]);
    expect(root.querySelector('.ai-pending__rows')).toBeNull();
  });

  it('确认与取消抛出事件，忙碌时禁用按钮', () => {
    const { root } = mount([], true, '确认办理');
    const [confirmBtn, cancelBtn] = [
      ...root.querySelectorAll('.ai-pending__btn'),
    ] as HTMLButtonElement[];
    expect(must(confirmBtn).textContent?.trim()).toBe('确认办理');
    expect(must(confirmBtn).disabled).toBe(true);
    expect(must(cancelBtn).disabled).toBe(true);
  });

  it('可用状态下点击分别抛 confirm 与 cancel', () => {
    const { events, root } = mount([]);
    const [confirmBtn, cancelBtn] = [
      ...root.querySelectorAll('.ai-pending__btn'),
    ] as HTMLButtonElement[];
    must(confirmBtn).dispatchEvent(new Event('click'));
    must(cancelBtn).dispatchEvent(new Event('click'));
    expect(events.confirm).toHaveBeenCalled();
    expect(events.cancel).toHaveBeenCalled();
  });
});
