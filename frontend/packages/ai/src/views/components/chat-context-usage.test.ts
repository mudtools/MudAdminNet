import type { AiContextUsage } from '@mud/contracts/ai';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import ChatContextUsage from './chat-context-usage.vue';

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Popover: defineComponent({
      name: 'PopoverStub',
      props: { open: { type: Boolean, default: false } },
      emits: ['update:open'],
      setup(props, { emit, slots }) {
        return () =>
          h('div', { class: 'popover-stub' }, [
            h(
              'button',
              {
                class: 'popover-trigger',
                type: 'button',
                onClick: () => emit('update:open', !props.open),
              },
              slots.default?.(),
            ),
            props.open
              ? h('div', { class: 'popover-body' }, slots.content?.())
              : null,
          ]);
      },
    }),
  };
});

function makeUsage(overrides: Partial<AiContextUsage> = {}): AiContextUsage {
  return {
    budgetTokens: 300_000,
    compacted: true,
    percent: 0.231,
    retainedMessages: 6,
    retainedTurns: 3,
    summaryTokens: 800,
    usedTokens: 69_300,
    breakdown: [
      { key: 'systemPrompt', tokens: 4150 },
      { key: 'tools', tokens: 23_630 },
      { key: 'messages', tokens: 0 },
      { key: 'skills', tokens: 1200 },
    ],
    ...overrides,
  };
}

describe('ChatContextUsage 上下文用量弹层', () => {
  it('点击触发器弹出分类堆叠条、图例行与紧凑数值', async () => {
    const wrapper = mount(ChatContextUsage, {
      props: { usage: makeUsage() },
    });

    expect(wrapper.text()).toContain('上下文 23%');
    expect(wrapper.text()).toContain('已压缩');
    expect(wrapper.find('.popover-body').exists()).toBe(false);

    await wrapper.find('.popover-trigger').trigger('click');

    const body = wrapper.find('.popover-body');
    expect(body.exists()).toBe(true);
    expect(body.text()).toContain('23%');
    expect(body.text()).toContain('已使用 69.3K / 300K');
    expect(body.text()).toContain('系统提示词');
    expect(body.text()).toContain('~4.15K');
    expect(body.text()).toContain('工具及子智能体');
    expect(body.text()).toContain('~23.63K');
    expect(body.text()).toContain('技能');
    expect(body.text()).not.toContain('对话消息');
    expect(body.text()).toContain('按本轮拼装估算');
  });

  it('无分类快照时展示回退提示与单色进度条', async () => {
    const wrapper = mount(ChatContextUsage, {
      props: { usage: makeUsage({ breakdown: null, compacted: false }) },
    });

    await wrapper.find('.popover-trigger').trigger('click');

    const body = wrapper.find('.popover-body');
    expect(body.text()).toContain('完成本轮对话后展示分类构成明细');
    expect(body.text()).not.toContain('历史已压缩');
    expect(body.find('.bg-primary.h-2, .bg-primary').exists()).toBe(true);
  });
});
