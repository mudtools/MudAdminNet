import type { AiChatBubble } from '@mud/core/ai';

import { describe, expect, it, vi } from 'vitest';

import { useAiChatPanels } from '../use-ai-chat-panels';

function assistant(partial: Partial<AiChatBubble> = {}): AiChatBubble {
  return {
    id: 'a1',
    role: 'assistant',
    content: '回答',
    seq: 1,
    ...partial,
  };
}

function setup(bubbles: AiChatBubble[]) {
  const focusTrigger = vi.fn();
  const events = {
    clearFeedback: vi.fn(),
    feedback: vi.fn(),
    regenerate: vi.fn(),
    saveDocument: vi.fn(),
  };
  const panels = useAiChatPanels(
    {
      canSaveDocument: () => false,
      focusTrigger,
      hasDetail: () => true,
      isLastAssistant: () => true,
      messages: () => bubbles,
      streaming: () => false,
    },
    events,
  );
  return { focusTrigger, events, panels };
}

describe('useAiChatPanels 浮层焦点回归', () => {
  it('关闭详情时把焦点还给打开它的元信息按钮', () => {
    const { focusTrigger, panels } = setup([assistant()]);

    panels.openDetail(assistant(), 'a1:meta');
    panels.closeSheets();

    expect(focusTrigger).toHaveBeenCalledWith('a1:meta');
  });

  it('从「更多」菜单进入详情时焦点仍归还「更多」（与 PC 同口径）', () => {
    const { focusTrigger, panels } = setup([assistant()]);

    panels.openDetail(assistant());
    panels.closeSheets();

    expect(focusTrigger).toHaveBeenCalledWith('a1:more');
  });

  it('关闭点踩浮层时焦点归还「踩」触发键', () => {
    const { focusTrigger, panels } = setup([assistant()]);

    panels.onDislike(assistant());
    panels.cancelFeedback();

    expect(focusTrigger).toHaveBeenCalledWith('a1:dislike');
  });

  it('提交点踩后关闭浮层并抛出归一化后的反馈事件', () => {
    const { events, panels } = setup([assistant()]);

    panels.onDislike(assistant());
    panels.toggleTag('incorrect');
    panels.submitFeedback();

    expect(events.feedback).toHaveBeenCalledWith('a1', {
      rating: 'bad',
      reasonTags: ['incorrect'],
      comment: null,
    });
    expect(panels.feedbackFor.value).toBe('');
  });
});
