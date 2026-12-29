import type { AiAgent } from '@/api/ai/agent/model';

import { mount } from '@vue/test-utils';
import { h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import AiAgentCard from '../ai-agent-card.vue';

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('@mud/foundation', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@mud/foundation')>();
  return {
    ...actual,
    formatDateTime: () => '2026-01-01 00:00:00',
  };
});

vi.mock('@mud/ui/business/entity-card', async () => {
  const { h: render } = await import('vue');
  const SlotHost = {
    setup(_: unknown, { slots }: any) {
      return () =>
        render('div', [
          slots.tags?.(),
          slots.corner?.(),
          slots.meta?.(),
          slots.actions?.(),
        ]);
    },
  };
  return { EntityCard: SlotHost, EntityCardField: SlotHost };
});

vi.mock('antdv-next', async () => {
  const { h: render } = await import('vue');
  return {
    Tag: {
      props: ['color'],
      setup(_: unknown, { slots }: any) {
        return () => render('span', slots.default?.());
      },
    },
  };
});

const ActionButton = {
  props: ['disabled', 'title'],
  emits: ['click'],
  setup(props: any, { emit, slots }: any) {
    return () =>
      h(
        'button',
        {
          class: 'action-button',
          disabled: props.disabled,
          title: props.title,
          onClick: () => emit('click'),
        },
        slots.default?.(),
      );
  },
};

function makeAgent(overrides: Partial<AiAgent> = {}): AiAgent {
  return {
    id: '1',
    agentKey: 'test-agent',
    name: '测试智能体',
    description: '描述',
    status: '0',
    isBuiltIn: false,
    visibleDomains: 'admin',
    publishedVersionNo: 2,
    publishedVersionId: 'pub-v2',
    draftVersionId: 'draft-v3',
    version: 5,
    ...overrides,
  };
}

function mountCard(record: AiAgent) {
  return mount(AiAgentCard, {
    props: { record },
    global: {
      directives: { access: {} },
      stubs: { 'action-button': ActionButton },
    },
  });
}

describe('智能体卡片删除入口', () => {
  it('已有草稿或已发布版本的智能体删除按钮保持可用并触发删除', async () => {
    const record = makeAgent();
    const wrapper = mountCard(record);
    const deleteButton = wrapper.findAll('.action-button').at(-1);

    expect(deleteButton?.attributes('disabled')).toBeUndefined();
    expect(deleteButton?.attributes('title')).toBeUndefined();
    await deleteButton?.trigger('click');
    expect(wrapper.emitted('delete')?.[0]).toEqual([record]);
  });

  it('内置系统助手保持禁用并展示原因', () => {
    const wrapper = mountCard(makeAgent({ isBuiltIn: true }));
    const deleteButton = wrapper.findAll('.action-button').at(-1);

    expect(deleteButton?.attributes('disabled')).toBeDefined();
    expect(deleteButton?.attributes('title')).toBe(
      'pages.ai.agent.deleteBlockedBuiltIn',
    );
  });
});
