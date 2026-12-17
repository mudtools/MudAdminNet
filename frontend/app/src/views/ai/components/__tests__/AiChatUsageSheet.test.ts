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
  it('展示已用/预算与裁剪摘要，接近上限时给出建议', () => {
    const { root } = mount(usage);
    const text = root.textContent ?? '';
    expect(text).toContain('已用约 48000 tokens（估算）');
    expect(text).toContain('预算占用 96%，剩余 4%');
    expect(text).toContain('预算上限 200000 字符');
    expect(text).toContain('历史已裁剪，摘要占用 1200 tokens');
    expect(text).toContain('上下文接近上限，建议开启新会话');
  });

  it('无用量数据时展示空态', () => {
    const { root } = mount(null);
    expect(root.querySelector('.ai-usage-detail')).toBeNull();
    expect(root.textContent).toContain('发送第一条消息后可查看上下文用量');
  });
});
