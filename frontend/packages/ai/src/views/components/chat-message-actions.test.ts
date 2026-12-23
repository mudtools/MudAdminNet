import type { AiChatBubble } from '@mud/core/ai';

import type { DOMWrapper } from '@vue/test-utils';

import { mount } from '@vue/test-utils';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import ChatMessageActions from './chat-message-actions.vue';

const clipboardMock = vi.hoisted(() => ({ copyText: vi.fn(async () => {}) }));

vi.mock('../clipboard', () => clipboardMock);

function mountActions(
  item: Partial<AiChatBubble> & Pick<AiChatBubble, 'content' | 'role'>,
  props: Record<string, unknown> = {},
  options: { attachTo?: HTMLElement } = {},
) {
  return mount(ChatMessageActions, {
    props: {
      item: { id: 'm1', ...item },
      streaming: false,
      ...props,
    },
    attachTo: options.attachTo,
  });
}

function assistant(overrides: Partial<AiChatBubble> = {}): AiChatBubble {
  return {
    id: 'a1',
    role: 'assistant',
    content: '回答正文',
    seq: 7,
    ...overrides,
  } as AiChatBubble;
}

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的 DOM/对象');
  }
  return value;
}

/** 按 aria-label 找按钮 */
function buttonByLabel(
  wrapper: ReturnType<typeof mountActions>,
  label: string,
): DOMWrapper<HTMLButtonElement> {
  return must(
    wrapper
      .findAll('button')
      .find((node) => node.attributes('aria-label') === label),
  );
}

/** 按可见文案找按钮（取消/提交反馈等无 aria-label 的按钮） */
function buttonByText(
  wrapper: ReturnType<typeof mountActions>,
  text: string,
): DOMWrapper<HTMLButtonElement> {
  return must(
    wrapper.findAll('button').find((node) => node.text().trim() === text),
  );
}

beforeEach(() => {
  vi.useFakeTimers();
  clipboardMock.copyText.mockClear();
  clipboardMock.copyText.mockResolvedValue(undefined);
});

afterEach(() => {
  vi.useRealTimers();
});

describe('ChatMessageActions 操作区显隐', () => {
  it('流式生成中隐藏赞/踩/更多，仅保留复制', () => {
    const wrapper = mountActions(assistant(), { streaming: true });

    expect(buttonByLabel(wrapper, '复制')).toBeTruthy();
    expect(wrapper.text()).not.toContain('AI 助手');
    expect(
      wrapper.findAll('button').map((n) => n.attributes('aria-label')),
    ).toEqual(['复制']);
  });

  it('助手消息非流式时提供复制/赞/踩', () => {
    const wrapper = mountActions(assistant());

    expect(
      wrapper.findAll('button').map((n) => n.attributes('aria-label')),
    ).toContain('点赞');
    expect(wrapper.text()).toContain('复制');
  });

  it('用户消息只有复制与编辑，无赞/踩/更多', () => {
    const wrapper = mountActions(
      { content: '我的问题', role: 'user', id: 'u1' },
      { editable: true },
    );

    const labels = wrapper
      .findAll('button')
      .map((n) => n.attributes('aria-label'));
    expect(labels).toContain('复制');
    expect(labels).toContain('编辑');
    expect(labels).not.toContain('点赞');
    expect(labels).not.toContain('点踩');
    expect(labels).not.toContain('更多操作');
  });

  it('操作行与元信息常驻可见，不依赖 hover / 键盘聚焦', () => {
    const wrapper = mountActions(
      assistant({ completedAt: new Date().toISOString() }),
    );
    const html = wrapper.html();

    expect(html).not.toContain('opacity-0');
    expect(html).not.toContain('group-hover:opacity-100');
    expect(html).not.toContain('group-focus-within:opacity-100');
    expect(wrapper.text()).toContain('复制');
    expect(wrapper.text()).toContain('刚刚');
  });
});

describe('ChatMessageActions 复制', () => {
  it('复制成功后短暂显示「已复制」并在 1.5 秒后恢复', async () => {
    const wrapper = mountActions(assistant());

    await buttonByLabel(wrapper, '复制').trigger('click');
    expect(clipboardMock.copyText).toHaveBeenCalledWith('回答正文');
    expect(wrapper.text()).toContain('已复制');

    await vi.advanceTimersByTimeAsync(1500);
    expect(wrapper.text()).not.toContain('已复制');
    expect(wrapper.text()).toContain('复制');
  });

  it('内容为空时复制按钮禁用', () => {
    const wrapper = mountActions(assistant({ content: '' }));
    expect(buttonByLabel(wrapper, '复制').attributes('disabled')).toBeDefined();
  });
});

describe('ChatMessageActions 赞/踩反馈', () => {
  it('点赞单击即提交 good，再次点击取消', async () => {
    const wrapper = mountActions(assistant());

    await buttonByLabel(wrapper, '点赞').trigger('click');
    expect(wrapper.emitted('feedback')).toEqual([
      [{ rating: 'good', reasonTags: [], comment: null }],
    ]);

    await wrapper.setProps({
      item: assistant({
        feedback: {
          rating: 'good',
          reasonTags: [],
          updateTime: '2026-12-22T10:00:00Z',
        },
      }),
    });
    await buttonByLabel(wrapper, '取消点赞').trigger('click');
    expect(wrapper.emitted('clearFeedback')).toHaveLength(1);
  });

  it('首次点踩只展开浮层、不落库；编辑态再点踩提交纯点踩', async () => {
    const wrapper = mountActions(assistant());

    await buttonByLabel(wrapper, '点踩').trigger('click');
    expect(wrapper.emitted('feedback')).toBeUndefined();
    expect(wrapper.text()).toContain('哪里不满意？');

    await buttonByLabel(wrapper, '提交点踩').trigger('click');
    expect(wrapper.emitted('feedback')).toEqual([
      [{ rating: 'bad', reasonTags: [], comment: null }],
    ]);
    expect(wrapper.text()).not.toContain('哪里不满意？');
  });

  it('选择原因标签与备注后提交', async () => {
    const wrapper = mountActions(assistant());

    await buttonByLabel(wrapper, '点踩').trigger('click');
    const tags = wrapper.findAll('button[role="checkbox"]');
    expect(tags.map((node) => node.text())).toEqual([
      '内容错误',
      '答非所问',
      '回答不完整',
      '信息过时',
      '引用不匹配',
      '其他',
    ]);
    await must(tags[0]).trigger('click');
    await must(tags[4]).trigger('click');

    const textarea = wrapper.find('textarea');
    await textarea.setValue('补充一点说明');

    await buttonByText(wrapper, '提交反馈').trigger('click');
    expect(wrapper.emitted('feedback')).toEqual([
      [
        {
          rating: 'bad',
          reasonTags: ['incorrect', 'citation_mismatch'],
          comment: '补充一点说明',
        },
      ],
    ]);
  });

  it('最多选择 3 个原因标签，选满后其余置灰', async () => {
    const wrapper = mountActions(assistant());
    await buttonByLabel(wrapper, '点踩').trigger('click');

    const tags = wrapper.findAll('button[role="checkbox"]');
    await must(tags[0]).trigger('click');
    await must(tags[1]).trigger('click');
    await must(tags[2]).trigger('click');

    const disabled = wrapper
      .findAll('button[role="checkbox"]')
      .filter((node) => node.attributes('disabled') !== undefined);
    expect(disabled).toHaveLength(3);
    expect(wrapper.text()).toContain('最多 3 个原因标签');
  });

  it('备注超过 200 字时阻止提交并提示', async () => {
    const wrapper = mountActions(assistant());
    await buttonByLabel(wrapper, '点踩').trigger('click');

    await wrapper.find('textarea').setValue('字'.repeat(201));
    expect(wrapper.text()).toContain('备注不能超过 200 字');
    expect(
      buttonByText(wrapper, '提交反馈').attributes('disabled'),
    ).toBeDefined();
  });

  it('取消点踩浮层不落库并撤销选中', async () => {
    const wrapper = mountActions(assistant());
    await buttonByLabel(wrapper, '点踩').trigger('click');
    await wrapper.find('button[role="checkbox"]').trigger('click');

    await buttonByText(wrapper, '取消').trigger('click');
    expect(wrapper.emitted('feedback')).toBeUndefined();
    expect(wrapper.text()).not.toContain('哪里不满意？');
  });

  it('已提交的点踩再次点击直接取消反馈', async () => {
    const wrapper = mountActions(
      assistant({
        feedback: {
          rating: 'bad',
          reasonTags: ['other'],
          comment: null,
          updateTime: '2026-12-22T10:00:00Z',
        },
      }),
    );

    await buttonByLabel(wrapper, '取消点踩').trigger('click');
    expect(wrapper.emitted('clearFeedback')).toHaveLength(1);
  });

  it('Esc 关闭浮层并把焦点还给点踩按钮', async () => {
    // 焦点断言要求组件挂到文档内（未挂载时 activeElement 不会指向元素）
    const host = document.createElement('div');
    document.body.appendChild(host);
    const wrapper = mountActions(assistant(), {}, { attachTo: host });
    const dislike = buttonByLabel(wrapper, '点踩');

    await dislike.trigger('click');
    expect(document.activeElement?.getAttribute('role')).toBe('checkbox');

    document.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await wrapper.vm.$nextTick();

    expect(wrapper.text()).not.toContain('哪里不满意？');
    expect(document.activeElement).toBe(dislike.element);

    wrapper.unmount();
    host.remove();
  });

  it('反馈请求进行中禁用赞/踩防重复提交', async () => {
    const wrapper = mountActions(assistant(), { pending: true });

    expect(buttonByLabel(wrapper, '点赞').attributes('disabled')).toBeDefined();
    expect(buttonByLabel(wrapper, '点踩').attributes('disabled')).toBeDefined();
  });
});
