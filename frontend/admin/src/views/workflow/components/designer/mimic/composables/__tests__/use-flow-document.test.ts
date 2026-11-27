import { createEmptyDocument } from '@mud/workflow/core';
import { describe, expect, it } from 'vitest';

import { useFlowDocument } from '../use-flow-document';

describe('useFlowDocument', () => {
  it('commit 后可撤销/重做并维护脏标记', () => {
    const flow = useFlowDocument();
    expect(flow.dirty.value).toBe(false);

    flow.commit((draft) => {
      draft.flowName = '请假';
    });
    expect(flow.document.value.flowName).toBe('请假');
    expect(flow.dirty.value).toBe(true);

    flow.undo();
    expect(flow.document.value.flowName).toBe('');
    flow.redo();
    expect(flow.document.value.flowName).toBe('请假');
  });

  it('markSaved 清除脏标记与历史', () => {
    const flow = useFlowDocument();
    flow.commit((draft) => {
      draft.flowName = '请假';
    });
    flow.markSaved();
    expect(flow.dirty.value).toBe(false);
    expect(flow.canUndo.value).toBe(false);
  });

  it('相同 historyKey 在合并窗口内只记录一条历史', () => {
    const flow = useFlowDocument();
    flow.commit(
      (draft) => {
        draft.flowName = 'a';
      },
      { historyKey: 'flowName' },
    );
    flow.commit(
      (draft) => {
        draft.flowName = 'ab';
      },
      { historyKey: 'flowName' },
    );
    flow.undo();
    expect(flow.document.value.flowName).toBe('');
  });

  it('load 后文档独立且不脏', () => {
    const flow = useFlowDocument();
    const next = createEmptyDocument();
    next.flowName = '加载';
    flow.load(next);
    expect(flow.document.value.flowName).toBe('加载');
    expect(flow.dirty.value).toBe(false);
  });
});
