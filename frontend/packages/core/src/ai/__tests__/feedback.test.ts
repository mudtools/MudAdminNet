import type { AiChatCitation, AiTurnFeedback } from '@mud/contracts/ai';

import type { AiChatBubble } from '../chat';
import type { AiApi } from '../client';

import { effectScope, ref } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  buildCitationCopyText,
  formatDuration,
  formatRelativeTime,
  formatTokenCount,
  formatTokenSummary,
  normalizeFeedbackPayload,
  useAiFeedback,
} from '../feedback';

/** 测试断言用：取值失败立即抛错，替代非空断言的静默放行 */
function must<T>(value: null | T | undefined): T {
  if (value === null || value === undefined) {
    throw new Error('缺少期望的对象');
  }
  return value;
}

const mocks = vi.hoisted(() => ({
  set: vi.fn(),
  clear: vi.fn(),
}));

/** 注入式 api 桩：只验证状态机行为与调用参数，不触达真实 http。 */
const api = {
  setTurnFeedback: (...args: unknown[]) => mocks.set(...args),
  clearTurnFeedback: (...args: unknown[]) => mocks.clear(...args),
} as unknown as AiApi;

function citation(partial: Partial<AiChatCitation>) {
  return {
    knowledgeId: 'k1',
    knowledgeName: '知识库',
    documentId: 'd1',
    fileName: '文档',
    chunkId: 'c1',
    chunkNo: 1,
    snippet: '',
    score: 1,
    ...partial,
  };
}

function assistant(partial: Partial<AiChatBubble> = {}): AiChatBubble {
  return {
    id: 'm-assistant',
    role: 'assistant',
    content: '回答',
    seq: 3,
    ...partial,
  };
}

function setup(bubbles: AiChatBubble[], sessionId = 's1') {
  const sessionRef = ref(sessionId);
  const messages = ref<AiChatBubble[]>([...bubbles]);
  const feedback = useAiFeedback({
    api,
    sessionId: sessionRef,
    messages,
  });
  return { sessionRef, messages, feedback };
}

describe('元信息格式化纯函数', () => {
  it('Token 缺失（undefined/null/0）走缺失态而非假 0', () => {
    expect(formatTokenCount()).toBe('—');
    expect(formatTokenCount(null)).toBe('—');
    expect(formatTokenCount(0)).toBe('—');
    expect(formatTokenCount(1234)).toBe('1,234');

    expect(formatTokenSummary()).toEqual({
      input: '—',
      output: '—',
      total: '—',
      available: false,
    });
    expect(formatTokenSummary(0, 0).available).toBe(false);
    // 单项缺失时不把缺失当 0 相加
    expect(formatTokenSummary(100, undefined)).toEqual({
      input: '100',
      output: '—',
      total: '—',
      available: true,
    });
    expect(formatTokenSummary(100, 25)).toEqual({
      input: '100',
      output: '25',
      total: '125',
      available: true,
    });
  });

  it('耗时按毫秒/秒换算且缺失返回「—」', () => {
    expect(formatDuration()).toBe('—');
    expect(formatDuration(0)).toBe('—');
    expect(formatDuration(-5)).toBe('—');
    expect(formatDuration(800)).toBe('800 ms');
    expect(formatDuration(2500)).toBe('2.50 s');
  });

  it('相对时间按 刚刚/分钟/小时/昨天/MM-DD/YYYY-MM-DD 分档', () => {
    const now = new Date(2026, 11, 22, 12, 0, 0);

    expect(formatRelativeTime(now, now)).toBe('刚刚');
    expect(formatRelativeTime(new Date(2026, 11, 22, 11, 55, 0), now)).toBe(
      '5 分钟前',
    );
    expect(formatRelativeTime(new Date(2026, 11, 22, 9, 0, 0), now)).toBe(
      '3 小时前',
    );
    expect(formatRelativeTime(new Date(2026, 11, 21, 18, 0, 0), now)).toBe(
      '昨天 18:00',
    );
    expect(formatRelativeTime(new Date(2026, 11, 19, 8, 30, 0), now)).toBe(
      '12-19 08:30',
    );
    expect(formatRelativeTime(new Date(2026, 11, 14, 8, 30, 0), now)).toBe(
      '2026-12-14 08:30',
    );

    expect(formatRelativeTime()).toBe('');
    expect(formatRelativeTime('不是时间')).toBe('');
  });
});

describe('buildCitationCopyText', () => {
  it('空引用返回空串', () => {
    expect(buildCitationCopyText()).toBe('');
    expect(buildCitationCopyText([])).toBe('');
    expect(buildCitationCopyText(null)).toBe('');
  });

  it('按 chunkNo 升序输出并按 chunkId 去重', () => {
    const text = buildCitationCopyText([
      citation({
        chunkId: 'c2',
        chunkNo: 2,
        fileName: 'A.txt',
        knowledgeName: '库A',
      }),
      citation({
        chunkId: 'c1',
        chunkNo: 1,
        fileName: 'B.txt',
        knowledgeName: '库B',
      }),
      citation({ chunkId: 'c1', chunkNo: 1, snippet: '重复' }),
    ]);

    expect(text).toBe(
      ['[1] 《B.txt》（库B）片段 1', '[2] 《A.txt》（库A）片段 2'].join('\n'),
    );
  });

  it('缺 chunkNo 时省略片段后缀', () => {
    expect(
      buildCitationCopyText([
        citation({ chunkId: 'c1', chunkNo: 0, fileName: '旧数据.txt' }),
      ]),
    ).toBe('[1] 《旧数据.txt》（知识库）');
  });
});

describe('normalizeFeedbackPayload', () => {
  it('好评强制清空原因标签与备注', () => {
    expect(
      normalizeFeedbackPayload({
        rating: 'good',
        reasonTags: ['incorrect'],
        comment: '其实还行',
      }),
    ).toEqual({ rating: 'good', reasonTags: [], comment: null });
  });

  it('差评过滤未知码、去重、裁剪至 3 个并清理空白备注', () => {
    expect(
      normalizeFeedbackPayload({
        rating: 'bad',
        reasonTags: [
          ' other ',
          'other',
          'bogus',
          'citation_mismatch',
          'outdated',
        ],
        comment: '   ',
      }),
    ).toEqual({
      rating: 'bad',
      reasonTags: ['other', 'citation_mismatch', 'outdated'],
      comment: null,
    });
  });
});

describe('useAiFeedback', () => {
  beforeEach(() => {
    mocks.set.mockReset();
    mocks.clear.mockReset();
  });

  it('提交成功应乐观更新并由服务端响应校准', async () => {
    const server: AiTurnFeedback = {
      rating: 'bad',
      reasonTags: ['incorrect'],
      comment: '答非所问',
      updateTime: '2026-12-22T10:00:00Z',
    };
    mocks.set.mockResolvedValue(server);
    const { messages, feedback } = setup([assistant()]);

    const ok = await feedback.setFeedback('m-assistant', {
      rating: 'bad',
      reasonTags: ['incorrect'],
      comment: '答非所问',
    });

    expect(ok).toBe(true);
    expect(mocks.set).toHaveBeenCalledWith('s1', 3, {
      rating: 'bad',
      reasonTags: ['incorrect'],
      comment: '答非所问',
    });
    expect(must(messages.value[0]).feedback).toEqual(server);
    expect(feedback.error.value).toBe('');
    expect(feedback.notice.value?.text).toBe('反馈已提交');
  });

  it('手动关闭成功提示应清除文案并撤销自动消退计时', async () => {
    vi.useFakeTimers();
    try {
      mocks.set.mockResolvedValue({
        rating: 'good',
        reasonTags: [],
        updateTime: '2026-12-22T10:00:00Z',
      });
      const { feedback } = setup([assistant()]);

      await feedback.setFeedback('m-assistant', { rating: 'good' });
      expect(feedback.notice.value?.text).toBe('反馈已提交');

      feedback.clearNotice();
      expect(feedback.notice.value).toBeNull();

      // 计时已被撤销：原 1.5s 自动消退到期后不得把提示弹回来
      vi.advanceTimersByTime(2000);
      expect(feedback.notice.value).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('提交失败应回滚到操作前状态并给出错误', async () => {
    const previous: AiTurnFeedback = {
      rating: 'good',
      reasonTags: [],
      updateTime: '2026-12-22T09:00:00Z',
    };
    mocks.set.mockRejectedValue(new Error('网络异常'));
    const { messages, feedback } = setup([assistant({ feedback: previous })]);

    const ok = await feedback.setFeedback('m-assistant', { rating: 'bad' });

    expect(ok).toBe(false);
    expect(must(messages.value[0]).feedback).toEqual(previous);
    expect(feedback.error.value).toContain('网络异常');
  });

  it('同一气泡提交中防重；不同气泡互不阻塞', async () => {
    const releases: Array<(value: AiTurnFeedback | null) => void> = [];
    mocks.set.mockImplementation(
      () =>
        new Promise<AiTurnFeedback | null>((resolve) => {
          releases.push(resolve);
        }),
    );
    const { messages, feedback } = setup([
      assistant({ id: 'm-a', seq: 1 }),
      assistant({ id: 'm-b', seq: 2 }),
    ]);

    const first = feedback.setFeedback('m-a', { rating: 'good' });
    const duplicate = feedback.setFeedback('m-a', { rating: 'bad' });
    const other = feedback.setFeedback('m-b', { rating: 'good' });

    expect(mocks.set).toHaveBeenCalledTimes(2);
    expect(feedback.isPending('m-a')).toBe(true);
    expect(await duplicate).toBe(false);

    expect(releases).toHaveLength(2);
    releases.forEach((release) => release(null));
    await Promise.all([first, other]);
    expect(feedback.isPending('m-a')).toBe(false);
    expect(messages.value.map((item) => item.feedback)).toEqual([null, null]);
  });

  it('用户消息或未落库（无 seq）不得提交反馈', async () => {
    const { feedback } = setup([
      { id: 'u', role: 'user', content: '问题' },
      assistant({ id: 'no-seq', seq: undefined }),
    ]);

    expect(await feedback.setFeedback('u', { rating: 'good' })).toBe(false);
    expect(await feedback.setFeedback('no-seq', { rating: 'good' })).toBe(
      false,
    );
    expect(mocks.set).not.toHaveBeenCalled();
  });

  it('无会话 ID 时不得提交反馈', async () => {
    const { feedback } = setup([assistant()], '');

    expect(await feedback.setFeedback('m-assistant', { rating: 'good' })).toBe(
      false,
    );
    expect(mocks.set).not.toHaveBeenCalled();
  });

  it('取消反馈成功由服务端校准并清理状态，失败回滚到操作前', async () => {
    const previous: AiTurnFeedback = {
      rating: 'bad',
      reasonTags: ['incorrect'],
      comment: null,
      updateTime: '2026-12-22T09:00:00Z',
    };
    mocks.clear.mockResolvedValueOnce(null);
    const { messages, feedback } = setup([assistant({ feedback: previous })]);

    await expect(feedback.clearFeedback('m-assistant')).resolves.toBe(true);
    expect(mocks.clear).toHaveBeenCalledWith('s1', 3);
    expect(must(messages.value[0]).feedback).toBeNull();
    expect(feedback.notice.value?.text).toBe('已取消反馈');

    mocks.clear.mockRejectedValueOnce(new Error('取消失败'));
    const failed = setup([assistant({ feedback: previous })]);
    await expect(
      failed.feedback.clearFeedback('m-assistant'),
    ).resolves.toBe(false);
    expect(must(failed.messages.value[0]).feedback).toEqual(previous);
    expect(failed.feedback.error.value).toContain('取消失败');
  });

  it('取消反馈在无会话、无 seq 或请求中时不得重复提交', async () => {
    const { feedback } = setup([
      assistant({ id: 'no-seq', seq: undefined }),
      { content: '问题', id: 'u', role: 'user' },
    ]);
    expect(await feedback.clearFeedback('no-seq')).toBe(false);
    expect(await feedback.clearFeedback('u')).toBe(false);

    const noSession = setup([assistant()], '');
    expect(await noSession.feedback.clearFeedback('m-assistant')).toBe(false);
    expect(mocks.clear).not.toHaveBeenCalled();
  });

  it('成功提示自动消退；作用域销毁时清理计时器', async () => {
    vi.useFakeTimers();
    try {
      mocks.set.mockResolvedValue({
        rating: 'good',
        reasonTags: [],
        updateTime: '2026-12-22T10:00:00Z',
      });
      const { feedback } = setup([assistant()]);
      await feedback.setFeedback('m-assistant', { rating: 'good' });
      expect(feedback.notice.value?.text).toBe('反馈已提交');

      vi.advanceTimersByTime(1600);
      expect(feedback.notice.value).toBeNull();

      await feedback.setFeedback('m-assistant', { rating: 'good' });
      const scope = effectScope();
      const scoped = scope.run(() => setup([assistant()]));
      if (!scoped) {
        throw new Error('scope 未执行');
      }
      mocks.set.mockResolvedValue({
        rating: 'good',
        reasonTags: [],
        updateTime: '2026-12-22T10:00:00Z',
      });
      await scoped.feedback.setFeedback('m-assistant', { rating: 'good' });
      expect(scoped.feedback.notice.value?.text).toBe('反馈已提交');
      scope.stop();
      expect(scoped.feedback.notice.value).toBeNull();
    } finally {
      vi.useRealTimers();
    }
  });

  it('clearError 可清除错误状态', async () => {
    mocks.set.mockRejectedValue(new Error('网络异常'));
    const { feedback } = setup([assistant()]);
    await feedback.setFeedback('m-assistant', { rating: 'bad' });
    expect(feedback.error.value).toContain('网络异常');

    feedback.clearError();
    expect(feedback.error.value).toBe('');
  });
});
