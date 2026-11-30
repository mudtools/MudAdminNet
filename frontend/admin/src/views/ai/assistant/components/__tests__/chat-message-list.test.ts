import { mount } from '@vue/test-utils';
import { h } from 'vue';

import { describe, expect, it } from 'vitest';

import ChatMessageList from '../chat-message-list.vue';

function mountList(
  props: {
    backgroundImg?: string;
    commands?: string[];
    messages?: {
      content: string;
      id: string;
      role: 'assistant' | 'user';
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
        ChatMessageItem: true,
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
