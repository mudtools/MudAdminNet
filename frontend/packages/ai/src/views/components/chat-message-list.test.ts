import type { AiChatCompactionItem } from '@mud/contracts/ai';

import { mount } from '@vue/test-utils';
import { h } from 'vue';

import { describe, expect, it } from 'vitest';

import ChatMessageList from './chat-message-list.vue';

const compaction = {
  id: 9001,
  sessionId: 's-1',
  throughSeq: 4,
  summary: '摘要原文',
  droppedTurns: 2,
  source: 'Passive',
  createdTime: '2026-01-01 00:00:00',
} as AiChatCompactionItem;

function mountList(
  props: {
    backgroundImg?: string;
    commands?: string[];
    compactions?: AiChatCompactionItem[];
    messages?: {
      content: string;
      id: string;
      role: 'assistant' | 'user';
      seq?: number;
    }[];
    openQuestions?: string[];
    openScript?: string;
    recommendedQuestions?: string[];
    streaming?: boolean;
  } = {},
) {
  return mount(ChatMessageList, {
    props: {
      canManageModels: false,
      messages: [],
      streaming: false,
      tools: [],
      ...props,
    },
    global: {
      stubs: {
        Button: {
          emits: ['click'],
          setup(_, { emit, slots }) {
            return () =>
              h('button', { onClick: () => emit('click') }, slots.default?.());
          },
        },
        ChatMessageItem: {
          props: ['canRegenerate', 'item'],
          setup(props: any) {
            return () =>
              h(
                'div',
                { class: 'msg-stub' },
                `${props.item.id}:${props.canRegenerate ? 'can' : 'no'}`,
              );
          },
        },
        ChatCompactionItem: {
          props: ['compaction'],
          setup(props: any) {
            return () =>
              h(
                'div',
                { class: 'compaction-stub' },
                `compact:${props.compaction.throughSeq}`,
              );
          },
        },
        Empty: {
          template: '<div><slot name="image" /><slot /></div>',
        },
        Tag: { template: '<span><slot /></span>' },
      },
    },
  });
}

describe('ChatMessageList 智能体交互快照', () => {
  it('展示开场白并点击推荐问题或快捷指令后发送原文', async () => {
    const wrapper = mountList({
      commands: ['/help', '/help', ' '],
      openQuestions: ['你能做什么？', ' 你能做什么？ ', ''],
      openScript: '你好，我是知识助手。',
    });

    expect(wrapper.text()).toContain('你好，我是知识助手。');
    const buttons = wrapper.findAll('button');
    expect(buttons).toHaveLength(2);
    await buttons[0]?.trigger('click');
    await buttons[1]?.trigger('click');

    expect(wrapper.emitted('sendText')).toEqual([['你能做什么？'], ['/help']]);
  });

  it('展示动态追问并在流式结束后允许发送', async () => {
    const wrapper = mountList({
      messages: [{ id: 'a1', role: 'assistant', content: '可以这样处理。' }],
      recommendedQuestions: ['如何验证结果？'],
    });

    expect(wrapper.text()).toContain('如何验证结果？');
    await wrapper.get('button').trigger('click');
    expect(wrapper.emitted('sendText')).toEqual([['如何验证结果？']]);

    await wrapper.setProps({ streaming: true });
    expect(wrapper.findAll('button')).toHaveLength(0);
  });

  it('仅最后一条助手消息允许重新生成', () => {
    const wrapper = mountList({
      messages: [
        { id: 'u1', role: 'user', content: '第一问' },
        { id: 'a1', role: 'assistant', content: '第一答' },
        { id: 'u2', role: 'user', content: '第二问' },
        { id: 'a2', role: 'assistant', content: '第二答' },
      ],
    });

    expect(wrapper.findAll('.msg-stub').map((node) => node.text())).toEqual([
      'u1:no',
      'a1:no',
      'u2:no',
      'a2:can',
    ]);
  });

  it('压缩记录按轮次插入时间线，未被折叠的剩余条目追加末尾', () => {
    const wrapper = mountList({
      compactions: [compaction],
      messages: [
        { id: 'u3', role: 'user', content: '第三问', seq: 5 },
        { id: 'a3', role: 'assistant', content: '第三答', seq: 6 },
      ],
    });

    expect(wrapper.text()).toContain('compact:4');
    expect(wrapper.find('.compaction-stub').exists()).toBe(true);
    // 压缩条目位于第一条 seq 大于 throughSeq 的消息之前
    const nodes = wrapper.findAll('.msg-stub, .compaction-stub');
    expect(nodes.map((node) => node.text())).toEqual([
      'compact:4',
      'u3:no',
      'a3:can',
    ]);
  });

  it('消息无 seq 时压缩记录追加到时间线末尾', () => {
    const wrapper = mountList({
      compactions: [compaction],
      messages: [{ id: 'live', role: 'assistant', content: '本轮回答' }],
    });

    const nodes = wrapper.findAll('.msg-stub, .compaction-stub');
    expect(nodes.map((node) => node.text())).toEqual(['live:can', 'compact:4']);
  });

  it('仅应用 HTTP 或同源相对背景地址', () => {
    const relative = mountList({ backgroundImg: '/assets/chat-bg.png' });
    expect(relative.get('[role="log"]').attributes('style')).toContain(
      '/assets/chat-bg.png',
    );

    const unsafe = mountList({ backgroundImg: 'javascript:alert(1)' });
    expect(unsafe.get('[role="log"]').attributes('style') ?? '').not.toContain(
      'javascript:',
    );
  });
});
