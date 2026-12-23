import type { AiContextUsage } from '@mud/contracts/ai';

import { createApp, defineComponent, h } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import AiChatUsageSheet from '../AiChatUsageSheet.vue';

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

const usage = {
  breakdown: [
    { key: 'systemPrompt', tokens: 1200 },
    { key: 'tools', tokens: 2400 },
    { key: 'messages', tokens: 44_400 },
  ],
  budgetTokens: 200000,
  compacted: true,
  percent: 0.96,
  summaryTokens: 1200,
  usedTokens: 48000,
} as unknown as AiContextUsage;

let app: ReturnType<typeof createApp> | undefined;

function mount(usageValue: AiContextUsage | null) {
  const root = document.createElement('div');
  document.body.append(root);
  app = createApp({
    render: () =>
      h(AiChatUsageSheet, {
        modelValue: true,
        percent: 96,
        remainPercent: 4,
        usage: usageValue,
      }),
  });
  app.mount(root);
  return { root };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('AiChatUsageSheet', () => {
  it('展示已用/预算、分类明细与堆叠条、裁剪摘要及接近上限建议', () => {
    const { root } = mount(usage);
    const text = root.textContent ?? '';
    expect(text).toContain('已使用 48K / 200K');
    expect(text).toContain('预算占用 96%，剩余 4%');
    expect(text).toContain('预算上限约 200K tokens');
    expect(text).toContain('系统提示词');
    expect(text).toContain('工具及子智能体');
    expect(text).toContain('对话消息');
    expect(text).toContain('~1.2K');
    expect(root.querySelectorAll('.ai-usage-stack__seg')).toHaveLength(3);
    expect(text).toContain('历史已裁剪，摘要占用 1200 tokens');
    expect(text).toContain('上下文接近上限，建议开启新会话');
  });

  it('无分类快照时展示待生成提示与单色进度条', () => {
    const { root } = mount({
      ...usage,
      breakdown: null,
      compacted: false,
      percent: 0.3,
    } as unknown as AiContextUsage);
    expect(root.textContent).toContain('完成本轮对话后展示分类明细');
    expect(root.querySelectorAll('.ai-usage-cat')).toHaveLength(0);
    expect(root.querySelectorAll('.ai-usage-stack__seg')).toHaveLength(1);
  });

  it('无用量数据时展示空态', () => {
    const { root } = mount(null);
    expect(root.querySelector('.ai-usage-detail')).toBeNull();
    expect(root.textContent).toContain('发送第一条消息后可查看上下文用量');
  });
});
