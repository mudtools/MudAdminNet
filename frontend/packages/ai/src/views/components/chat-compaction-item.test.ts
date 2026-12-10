import type { AiChatCompactionItem } from '@mud/contracts/ai';

import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import ChatCompactionItem from './chat-compaction-item.vue';

function build(
  overrides: Partial<AiChatCompactionItem> = {},
): AiChatCompactionItem {
  return {
    id: 1,
    sessionId: 's-1',
    throughSeq: 4,
    summary: '已折叠的历史摘要',
    droppedTurns: 2,
    source: 'Passive',
    createdTime: '2026-01-01 00:00:00',
    ...overrides,
  };
}

describe('ChatCompactionItem 压缩记录时间线', () => {
  it('展示压缩轮次与触发来源，默认不展示摘要', async () => {
    const wrapper = mount(ChatCompactionItem, {
      props: { compaction: build() },
    });

    expect(wrapper.text()).toContain('第 4 轮前的内容已压缩为摘要');
    expect(wrapper.text()).toContain('自动压缩');
    expect(wrapper.text()).not.toContain('已折叠的历史摘要');

    await wrapper.get('button').trigger('click');
    expect(wrapper.text()).toContain('已折叠的历史摘要');
    expect(wrapper.get('button').attributes('aria-expanded')).toBe('true');

    await wrapper.get('button').trigger('click');
    expect(wrapper.text()).not.toContain('已折叠的历史摘要');
  });

  it('手动触发的压缩记录标注来源', () => {
    const wrapper = mount(ChatCompactionItem, {
      props: { compaction: build({ source: 'Trigger' }) },
    });

    expect(wrapper.text()).toContain('手动触发');
  });
});
