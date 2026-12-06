import type { AiSessionSummaryItem } from '@mud/contracts/ai';

import { describe, expect, it } from 'vitest';

import { selectVisibleSessions } from '../session-selectors.js';

const base = {
  lastMessageAt: '2026-12-01T10:00:00Z',
  modelKey: 'm1',
  turnCount: 1,
};

const sessions: AiSessionSummaryItem[] = [
  { ...base, sessionId: 'common', title: '普通对话' },
  { ...base, agentId: '11', sessionId: 'agent-1', title: '智能体对话' },
  {
    ...base,
    scopeId: '77',
    scopeKind: 'knowledge',
    sessionId: 'kb-1',
    title: '库内问答',
  },
  {
    ...base,
    scopeId: '88',
    scopeKind: 'knowledge',
    sessionId: 'kb-2',
    title: '另一个库',
  },
];

describe('selectVisibleSessions', () => {
  it('未指定作用域时返回全部会话', () => {
    expect(selectVisibleSessions(sessions, null)).toHaveLength(4);
    expect(selectVisibleSessions(sessions, {})).toHaveLength(4);
    expect(
      selectVisibleSessions(sessions, { kind: 'knowledge', id: null }),
    ).toHaveLength(4);
  });

  it('知识库作用域只保留该库会话', () => {
    const visible = selectVisibleSessions(sessions, {
      id: '77',
      kind: 'knowledge',
    });
    expect(visible.map((item) => item.sessionId)).toEqual(['kb-1']);
  });

  it('智能体作用域排除知识库会话', () => {
    const visible = selectVisibleSessions(sessions, {
      id: '11',
      kind: 'agent',
    });
    expect(visible.map((item) => item.sessionId)).toEqual(['agent-1']);
  });
});
