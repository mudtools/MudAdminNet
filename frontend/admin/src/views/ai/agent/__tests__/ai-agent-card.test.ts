import type { AiAgent } from '@/api/ai/agent/model';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import { createAgentActions } from '../agent-actions';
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
  const CardActions = {
    props: ['items'],
    setup(props: any) {
      return () =>
        render(
          'div',
          (props.items as any[])
            .filter((item) => !item.hidden)
            .map((item) =>
              render(
                'button',
                {
                  class: 'action-button',
                  disabled: item.disabled,
                  onClick: () => {
                    if (!item.disabled) {
                      item.onClick?.();
                    }
                  },
                },
                item.label,
              ),
            ),
        );
    },
  };
  return { CardActions, EntityCard: SlotHost, EntityCardField: SlotHost };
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

function makeAgent(overrides: Partial<AiAgent> = {}): AiAgent {
  return {
    agentKey: 'test-agent',
    description: '描述',
    draftVersionId: 'draft-v3',
    id: '1',
    isBuiltIn: false,
    name: '测试智能体',
    publishedVersionId: 'pub-v2',
    publishedVersionNo: 2,
    status: '0',
    version: 5,
    visibleDomains: 'admin',
    ...overrides,
  };
}

function mountCard(record: AiAgent) {
  const onDelete = vi.fn();
  const actions = createAgentActions(record, {
    canEdit: true,
    canPublish: true,
    canQuery: true,
    canRemove: true,
    onDelete,
    onEdit: vi.fn(),
    onOrchestrate: vi.fn(),
    onPublish: vi.fn(),
    onToggleStatus: vi.fn(),
    onVersions: vi.fn(),
    t: (key: string) => key,
  });
  const wrapper = mount(AiAgentCard, {
    global: { directives: { access: {} } },
    props: { actions, record },
  });
  return { onDelete, wrapper };
}

describe('智能体卡片删除入口', () => {
  it('已有草稿或已发布版本的智能体删除按钮保持可用并触发删除', async () => {
    const record = makeAgent();
    const { onDelete, wrapper } = mountCard(record);
    const deleteButton = wrapper.findAll('.action-button').at(-1);

    expect(deleteButton?.text()).toBe('pages.ai.agent.removeAction');
    expect(deleteButton?.attributes('disabled')).toBeUndefined();
    await deleteButton?.trigger('click');
    expect(onDelete).toHaveBeenCalledWith(record);
  });

  it('内置系统助手删除动作保持禁用且不可触发', async () => {
    const { onDelete, wrapper } = mountCard(makeAgent({ isBuiltIn: true }));
    const deleteButton = wrapper.findAll('.action-button').at(-1);

    expect(deleteButton?.attributes('disabled')).toBeDefined();
    await deleteButton?.trigger('click');
    expect(onDelete).not.toHaveBeenCalled();
  });
});
