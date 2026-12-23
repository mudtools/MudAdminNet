/* eslint-disable vue/one-component-per-file, vue/require-prop-types */
import type { AiChatBubble } from '@mud/core/ai';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import ChatMessageItem from './chat-message-item.vue';

/** Markdown 渲染替身：只需回显内容，用于断言"只渲染一次"。 */
vi.mock('./chat-markdown.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'ChatMarkdown',
      props: {
        citations: { default: undefined, type: Array },
        content: { default: '', type: String },
        mermaid: Boolean,
        streaming: Boolean,
      },
      setup(props) {
        return () =>
          h(
            'div',
            {
              class: 'md-stub',
              'data-citations': props.citations ? 'yes' : 'no',
              'data-mermaid': String(props.mermaid),
              'data-streaming': String(props.streaming),
            },
            props.content,
          );
      },
    }),
  };
});

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string) =>
    defineComponent({
      name,
      setup(_, { slots }) {
        return () => h('div', slots.default?.());
      },
    });
  return {
    ...actual,
    Alert: defineComponent({
      name: 'AlertStub',
      props: ['message'],
      setup(props) {
        return () => h('div', { class: 'alert-stub' }, props.message);
      },
    }),
    Button: defineComponent({
      name: 'ButtonStub',
      emits: ['click'],
      setup(_, { emit, slots }) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    }),
    Image: passthrough('ImageStub'),
    Tag: passthrough('TagStub'),
    TextArea: defineComponent({
      name: 'TextAreaStub',
      setup() {
        return () => h('textarea');
      },
    }),
  };
});

function mountItem(
  item: Partial<AiChatBubble> & Pick<AiChatBubble, 'content' | 'role'>,
) {
  return mount(ChatMessageItem, {
    props: {
      item: { id: 'm1', ...item },
      streaming: false,
    },
  });
}

describe('ChatMessageItem 气泡渲染', () => {
  it('用户消息只渲染一次（纯文本不再走 Markdown）', () => {
    const wrapper = mountItem({ content: '你是谁？', role: 'user' });

    expect(wrapper.text().split('你是谁？').length - 1).toBe(1);
    expect(wrapper.find('.md-stub').exists()).toBe(false);
  });

  it('用户消息带附件时正文仍只渲染一次', () => {
    const wrapper = mountItem({
      attachments: [{ kind: 'text', name: '说明.txt', ossId: '1' }],
      content: '请查收',
      role: 'user',
    });

    expect(wrapper.text().split('请查收').length - 1).toBe(1);
    expect(wrapper.find('.md-stub').exists()).toBe(false);
  });

  it('展示「我」与「AI 助手」角色标识', () => {
    const user = mountItem({ content: '问题', role: 'user' });
    const assistant = mountItem({ content: '答复', role: 'assistant' });

    expect(user.text()).toContain('我');
    expect(assistant.text()).toContain('AI 助手');
    expect(assistant.find('.md-stub').text()).toBe('答复');
  });

  it('思考过程走 Markdown 渲染并关闭 Mermaid、不关联正文引用', async () => {
    const citations = [
      {
        chunkId: 'c1',
        chunkNo: 1,
        documentId: 'd1',
        fileName: '制度.txt',
        knowledgeId: 'k1',
        knowledgeName: '规章',
        score: 0.9,
        snippet: '片段',
      },
    ];
    const item: Partial<AiChatBubble> & Pick<AiChatBubble, 'content' | 'role'> =
      {
        citations,
        content: '',
        reasoning: '- **先看**[1]\n```mermaid\ngraph TD;\n```',
        role: 'assistant',
      };
    // 思考流式中且尚无正文：思考区默认展开，streaming=true
    const thinking = mount(ChatMessageItem, {
      props: { item: { id: 'm1', ...item }, streaming: true },
    });
    const thinkingStub = thinking.find('.chat-reasoning .md-stub');
    expect(thinkingStub.exists()).toBe(true);
    expect(thinkingStub.attributes('data-streaming')).toBe('true');
    expect(thinkingStub.attributes('data-mermaid')).toBe('false');
    expect(thinkingStub.attributes('data-citations')).toBe('no');

    // 正文开始后思考区收起，手动展开后正文与思考区各自渲染，思考区仍关闭 Mermaid 与引用
    const answered = mountItem({ ...item, content: '正式答复' });
    expect(answered.find('.chat-reasoning').exists()).toBe(false);
    await answered.find('button[aria-expanded]').trigger('click');
    const blocks = answered.findAll('.md-stub');
    expect(blocks).toHaveLength(2);
    const reasoningBlock = blocks.at(0);
    const bodyBlock = blocks.at(1);
    expect(reasoningBlock?.attributes('data-mermaid')).toBe('false');
    expect(reasoningBlock?.attributes('data-citations')).toBe('no');
    expect(reasoningBlock?.attributes('data-streaming')).toBe('false');
    expect(bodyBlock?.text()).toBe('正式答复');
  });
});
