import type { AiChatCitation } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import type { DOMWrapper } from '@vue/test-utils';

import { mount } from '@vue/test-utils';

import { formatFullTime } from '@mud/core/ai';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import ChatMessageActions from './chat-message-actions.vue';

const clipboardMock = vi.hoisted(() => ({ copyText: vi.fn(async () => {}) }));

vi.mock('../clipboard', () => clipboardMock);

/** 一条最小可用的引用（用于「复制引用」菜单项显隐） */
const citation: AiChatCitation = {
  chunkId: 'c1',
  chunkNo: 1,
  documentId: 'd1',
  fileName: '文档一',
  knowledgeId: 'k1',
  knowledgeName: '知识库一',
  score: 0.9,
  snippet: '片段原文',
};

function mountActions(
  item: Partial<AiChatBubble> & Pick<AiChatBubble, 'content' | 'role'>,
  props: Record<string, unknown> = {},
) {
  return mount(ChatMessageActions, {
    props: {
      item: { id: 'm1', ...item },
      streaming: false,
      ...props,
    },
    global: {
      stubs: { Teleport: true },
    },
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

describe('ChatMessageActions 更多菜单', () => {
  it('按条件渲染：有引用出现复制引用，无权限不出现保存文档', async () => {
    const withoutCitations = mountActions(assistant(), {
      canRegenerate: true,
      canSaveDocument: false,
    });
    await buttonByLabel(withoutCitations, '更多操作').trigger('click');
    const text = withoutCitations.text();
    expect(text).not.toContain('复制引用');
    expect(text).not.toContain('保存为文档');
    expect(text).toContain('重新生成');

    const withCitations = mountActions(assistant({ citations: [citation] }), {
      canSaveDocument: true,
    });
    await buttonByLabel(withCitations, '更多操作').trigger('click');
    expect(withCitations.text()).toContain('复制引用');
    expect(withCitations.text()).toContain('保存为文档');
  });

  it('无可用元信息时不出现「查看消息详情」', async () => {
    // 保留「重新生成」使菜单存在，仅缺元信息
    const wrapper = mountActions(assistant({ modelKey: undefined }), {
      canRegenerate: true,
    });
    await buttonByLabel(wrapper, '更多操作').trigger('click');

    expect(buttonByText(wrapper, '重新生成')).toBeTruthy();
    // 负向断言不能用「取不到即抛错」的 helper，直接校验文案缺席
    expect(wrapper.text()).not.toContain('查看消息详情');
  });

  it('点击外部关闭菜单', async () => {
    const wrapper = mountActions(assistant(), { canRegenerate: true });
    await buttonByLabel(wrapper, '更多操作').trigger('click');
    expect(wrapper.text()).toContain('重新生成');

    document.dispatchEvent(new PointerEvent('pointerdown', { bubbles: true }));
    await wrapper.vm.$nextTick();
    expect(wrapper.text()).not.toContain('重新生成');
  });

  it('真实 Teleport 挂到 body，菜单项可点击且不被误判为外部点击', async () => {
    const wrapper = mount(ChatMessageActions, {
      props: { item: assistant(), streaming: false, canRegenerate: true },
      attachTo: document.body,
    });
    try {
      await buttonByLabel(wrapper, '更多操作').trigger('click');
      const menu = document.body.querySelector<HTMLElement>('[role="menu"]');
      expect(menu).not.toBeNull();
      expect(wrapper.element.contains(menu)).toBe(false);

      const regenItem = Array.from(
        menu?.querySelectorAll<HTMLButtonElement>('[role="menuitem"]') ?? [],
      ).find((el) => el.textContent?.includes('重新生成'));
      expect(regenItem).toBeDefined();

      regenItem?.dispatchEvent(
        new PointerEvent('pointerdown', { bubbles: true }),
      );
      regenItem?.click();
      await wrapper.vm.$nextTick();

      expect(wrapper.emitted('regenerate')).toHaveLength(1);
      expect(document.body.querySelector('[role="menu"]')).toBeNull();
    } finally {
      wrapper.unmount();
    }
  });
});

describe('ChatMessageActions 元信息与详情', () => {
  it('展示模型名与相对时间，降级标识可提示原模型', () => {
    const wrapper = mountActions(
      assistant({
        modelKey: 'm-main',
        degradedFrom: 'm-origin',
        completedAt: new Date().toISOString(),
      }),
      {
        resolveModelName: (key?: null | string) =>
          key === 'm-main' ? '主模型' : key === 'm-origin' ? '原模型' : '',
      },
    );

    expect(wrapper.text()).toContain('主模型');
    expect(wrapper.text()).toContain('降级');
    expect(wrapper.find('[title="已从 原模型 降级为 主模型"]').exists()).toBe(
      true,
    );
  });

  it('模型缺失时回退 modelKey 原文', () => {
    const wrapper = mountActions(assistant({ modelKey: 'raw-key' }));
    expect(wrapper.text()).toContain('raw-key');
  });

  it('无任何元信息时整行隐藏', () => {
    const wrapper = mountActions(assistant({ modelKey: undefined }));
    const text = wrapper.text();

    expect(text).not.toContain('刚刚');
    expect(text).not.toContain('降级');
    // 操作区只剩复制/赞/踩，没有任何模型名兜底原文
    expect(text).not.toContain('undefined');
  });

  it('详情浮层展示 Token 与耗时，缺失走「—」不显示 0', async () => {
    const wrapper = mountActions(
      assistant({
        inputTokens: 120,
        outputTokens: 0,
        durationMs: 1500,
        modelKey: 'm1',
        completedAt: '2026-12-22T10:00:00Z',
      }),
      { resolveModelName: () => '模型一' },
    );

    await buttonByLabel(wrapper, '更多操作').trigger('click');
    await buttonByText(wrapper, '查看消息详情').trigger('click');

    const text = wrapper.text();
    expect(text).toContain('模型一');
    expect(text).toContain('输入 Token');
    expect(text).toContain('120');
    expect(text).toContain('输出 Token');
    expect(text).toContain('—');
    expect(text).toContain('1.50 s');
    // 完整时间跟随运行环境时区渲染，这里只校验渲染口径一致
    expect(text).toContain(formatFullTime('2026-12-22T10:00:00Z'));
  });

  it('参数调试开启时详情追加生效采样参数', async () => {
    const wrapper = mountActions(assistant({ modelKey: 'm1' }), {
      debugSampling: true,
      effectiveParameters: { temperature: 0.7, maxOutputTokens: 1024 },
    });

    await buttonByLabel(wrapper, '更多操作').trigger('click');
    await buttonByText(wrapper, '查看消息详情').trigger('click');
    expect(wrapper.text()).toContain('温度');
    expect(wrapper.text()).toContain('0.7');
  });
});
