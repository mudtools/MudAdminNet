import type { AiKnowledgeProofreadItem } from '@/api/ai/knowledge/model';

import { describe, expect, it } from 'vitest';

import {
  autoMergeParagraphs,
  createPageState,
  orderChanged,
  reduceProofreadEditor,
  removedOriginLineIds,
} from '../proofread-editor-model';

const boxOf = (top: number) => ({
  bottom: top + 20,
  left: 10,
  right: 200,
  top,
});

function line(
  id: string,
  text: string,
  overrides: Partial<AiKnowledgeProofreadItem> = {},
): AiKnowledgeProofreadItem {
  return {
    ...boxOf(90),
    convertibleTable: false,
    itemType: 'line',
    lockedKind: null,
    modified: false,
    needsReview: false,
    origin: 'baseline',
    originGroupKey: 'g0',
    originLineIds: [id],
    score: 0.9,
    text,
    ...overrides,
  };
}

const makeBaseState = () =>
  createPageState([line('g0l0', '第一行'), line('g0l1', '第二行')]);

describe('proofread-editor-model', () => {
  it('基线状态记录行 ID 顺序且未变更', () => {
    const state = makeBaseState();
    expect(state.baselineSequence).toEqual(['g0l0', 'g0l1']);
    expect(orderChanged(state)).toBe(false);
    expect(removedOriginLineIds(state)).toEqual([]);
  });

  it('编辑文本裁剪首尾空白并标记修改', () => {
    const state = reduceProofreadEditor(makeBaseState(), {
      key: 'b0',
      text: '  修正文本  ',
      type: 'edit',
    });
    expect(state.items[0]?.text).toBe('修正文本');
    expect(state.items[0]?.modified).toBe(true);
    expect(orderChanged(state)).toBe(false);
  });

  it('合并相邻行拼接文本并集框与加权置信度', () => {
    const state = reduceProofreadEditor(makeBaseState(), {
      key: 'b0',
      type: 'mergeNext',
    });
    expect(state.items).toHaveLength(1);
    expect(state.items[0]?.text).toBe('第一行第二行');
    expect(state.items[0]?.originLineIds).toEqual(['g0l0', 'g0l1']);
    expect(state.items[0]?.score).toBeCloseTo(0.9, 5);
    expect(removedOriginLineIds(state)).toEqual([]);
  });

  it('英文断行合并补空格且跨末行不合并', () => {
    const state = reduceProofreadEditor(
      createPageState([line('a', 'inter'), line('b', 'national')]),
      { key: 'b0', type: 'mergeNext' },
    );
    expect(state.items[0]?.text).toBe('inter national');

    const tail = reduceProofreadEditor(state, { key: 'b0', type: 'mergeNext' });
    expect(tail).toBe(state);
  });

  it('剔除行进入派生剔除集合且不影响其余行顺序判定', () => {
    const removed = reduceProofreadEditor(makeBaseState(), {
      key: 'b0',
      type: 'remove',
    });
    expect(removedOriginLineIds(removed)).toEqual(['g0l0']);
    expect(orderChanged(removed)).toBe(false);

    const reordered = reduceProofreadEditor(makeBaseState(), {
      delta: 1,
      key: 'b0',
      type: 'move',
    });
    expect(reordered.items.map((item) => item.text)).toEqual([
      '第二行',
      '第一行',
    ]);
    expect(orderChanged(reordered)).toBe(true);
  });

  it('下方补录使用参考行下方默认框且键单调递增', () => {
    const state = reduceProofreadEditor(makeBaseState(), {
      key: 'b0',
      type: 'insertBelow',
    });
    expect(state.items).toHaveLength(3);
    expect(state.items[1]?.clientKey).toBe('m1');
    expect(state.items[1]?.origin).toBe('manual');
    expect(state.items[1]?.box).not.toBeNull();

    const again = reduceProofreadEditor(state, { type: 'append' });
    expect(again.items.at(-1)?.clientKey).toBe('m2');
  });

  it('画框补录按框中心纵向插入到对应阅读位置', () => {
    const state = reduceProofreadEditor(
      createPageState([
        line('g0l0', '上', boxOf(180)),
        line('g0l1', '下', boxOf(380)),
      ]),
      {
        box: { bottom: 300, left: 20, right: 120, top: 280 },
        type: 'drawInsert',
      },
    );
    expect(state.items.map((item) => item.clientKey)).toEqual([
      'b0',
      'm1',
      'b1',
    ]);
    expect(state.items[1]?.origin).toBe('manual');
  });

  it('锁定表格块解锁为可编辑文本行', () => {
    const locked = line('', '', {
      convertibleTable: true,
      itemType: 'lockedSection',
      originGroupKey: 'g1',
      originLineIds: [],
      tableLines: [
        {
          bottom: 70,
          left: 10,
          score: 0.8,
          right: 90,
          text: '单元格一',
          top: 60,
        },
        {
          bottom: 90,
          left: 10,
          score: 0.7,
          right: 90,
          text: '单元格二',
          top: 80,
        },
      ],
    });
    const state = reduceProofreadEditor(createPageState([locked]), {
      groupKey: 'g1',
      pageHeight: 842,
      type: 'convertTable',
    });
    expect(state.items).toHaveLength(2);
    expect(state.items[0]?.text).toBe('单元格一');
    expect(state.items[0]?.itemType).toBe('line');
    expect(state.items[0]?.origin).toBe('manual');
    expect(state.items[0]?.modified).toBe(true);
    // 展开行认领原锁定组，重放时按组归位，避免基线兜底重复输出该组文本
    expect(state.items.map((item) => item.originGroupKey)).toEqual([
      'g1',
      'g1',
    ]);
  });

  it('锁定表格展开行的框纵向收敛在页高范围内', () => {
    const locked = line('', '', {
      ...boxOf(830),
      convertibleTable: true,
      itemType: 'lockedSection',
      originGroupKey: 'g1',
      originLineIds: [],
      tableLines: [
        { bottom: 70, left: 10, score: null, right: 90, text: '一', top: 60 },
        { bottom: 90, left: 10, score: null, right: 90, text: '二', top: 80 },
        { bottom: 110, left: 10, score: null, right: 90, text: '三', top: 100 },
      ],
    });
    const state = reduceProofreadEditor(createPageState([locked]), {
      groupKey: 'g1',
      pageHeight: 842,
      type: 'convertTable',
    });
    expect(state.items).toHaveLength(3);
    for (const item of state.items) {
      expect(item.box).not.toBeNull();
      expect(item.box?.top ?? 0).toBeLessThanOrEqual(842 - 24);
      expect(item.box?.bottom ?? 0).toBeLessThanOrEqual(842);
    }
  });

  it('移动与合并拒绝跨越锁定块', () => {
    const locked = line('', '', {
      convertibleTable: false,
      itemType: 'lockedSection',
      originGroupKey: 'g1',
      originLineIds: [],
    });
    const state = createPageState([line('a', '正文行'), locked]);

    const moved = reduceProofreadEditor(state, {
      delta: 1,
      key: 'b0',
      type: 'move',
    });
    expect(moved).toBe(state);

    const merged = reduceProofreadEditor(state, {
      key: 'b0',
      type: 'mergeNext',
    });
    expect(merged).toBe(state);
  });

  it('整页粘贴按换行拆分多行补录', () => {
    const state = reduceProofreadEditor(makeBaseState(), {
      text: '整页一\n\n 整页二 \n',
      type: 'pastePage',
    });
    expect(state.items).toHaveLength(4);
    expect(state.items[2]?.text).toBe('整页一');
    expect(state.items[3]?.text).toBe('整页二');
  });

  it('重置本页丢弃全部编辑回到基线', () => {
    const edited = reduceProofreadEditor(makeBaseState(), {
      key: 'b0',
      text: '改动',
      type: 'edit',
    });
    const reset = reduceProofreadEditor(edited, {
      baseline: [line('g0l0', '第一行'), line('g0l1', '第二行')],
      type: 'reset',
    });
    expect(reset).toEqual(makeBaseState());
  });
});

const atTop = (top: number) => ({ bottom: top + 20, top });

function wrappedLine(id: string, text: string, top: number) {
  return line(id, text, atTop(top));
}

describe('autoMergeParagraphs', () => {
  it('同组连续折行合并为整段并累计合并次数', () => {
    const state = createPageState([
      wrappedLine(
        'g0l0',
        '由于不能胜任本岗位工作或其他原因，部门填写《在职人员脱岗',
        90,
      ),
      wrappedLine(
        'g0l1',
        '培训单》将不合格员工退回到人力资源部进行脱岗培训，培训期',
        112,
      ),
      wrappedLine('g0l2', '间按照本地最低工资标准发放。', 134),
    ]);
    const result = autoMergeParagraphs(state);
    expect(result.mergedCount).toBe(2);
    expect(result.state.items).toHaveLength(1);
    expect(result.state.items[0]?.text).toBe(
      '由于不能胜任本岗位工作或其他原因，部门填写《在职人员脱岗培训单》将不合格员工退回到人力资源部进行脱岗培训，培训期间按照本地最低工资标准发放。',
    );
    expect(result.state.items[0]?.originLineIds).toEqual([
      'g0l0',
      'g0l1',
      'g0l2',
    ]);
    expect(result.state.items[0]?.modified).toBe(true);
  });

  it('上一行已收句或下一行以编号开头时不合并', () => {
    const sentenceEnd = createPageState([
      wrappedLine('a', '这是一段已经结束的完整句子。', 90),
      wrappedLine('b', '这是紧随其后的另一段正文内容', 112),
    ]);
    const ended = autoMergeParagraphs(sentenceEnd);
    expect(ended.mergedCount).toBe(0);
    expect(ended.state).toBe(sentenceEnd);

    const listStart = createPageState([
      wrappedLine('a', '这是一段尚未结束的正文第一行内容', 90),
      wrappedLine('b', '1、这是新开始的列表条目内容', 112),
    ]);
    expect(autoMergeParagraphs(listStart).mergedCount).toBe(0);
  });

  it('短标题行不会与正文合并', () => {
    const state = createPageState([
      wrappedLine('a', '第三节薪酬与福利', 90),
      wrappedLine('b', '员工工资均以税前值计算并发放', 112),
    ]);
    expect(autoMergeParagraphs(state).mergedCount).toBe(0);
  });

  it('跨组、补录行与锁定块不参与自动合并', () => {
    const crossGroup = createPageState([
      wrappedLine('a', '这是一段尚未结束的正文第一行内容', 90),
      line('b', '这是另一组尚未结束的正文第二行内容', {
        ...atTop(112),
        originGroupKey: 'g1',
      }),
    ]);
    expect(autoMergeParagraphs(crossGroup).mergedCount).toBe(0);

    const manual = createPageState([
      wrappedLine('a', '这是一段尚未结束的正文第一行内容', 90),
      line('b', '这是人工补录尚未结束的正文第二行', {
        ...atTop(112),
        origin: 'manual',
      }),
    ]);
    expect(autoMergeParagraphs(manual).mergedCount).toBe(0);

    const locked = createPageState([
      wrappedLine('a', '这是一段尚未结束的正文第一行内容', 90),
      line('', '', {
        convertibleTable: false,
        itemType: 'lockedSection',
        originLineIds: [],
      }),
    ]);
    expect(autoMergeParagraphs(locked).mergedCount).toBe(0);
  });

  it('行间距明显大于正文行距时不合并', () => {
    const state = createPageState([
      wrappedLine('a', '第一段结尾带句号的正文内容。', 90),
      wrappedLine('b', '第二段结尾带句号的正文内容。', 112),
      wrappedLine('c', '第三段结尾带句号的正文内容。', 134),
      wrappedLine('d', '这是一段尚未结束的正文第一行内容', 156),
      wrappedLine('e', '隔开较大行距后另起的正文第二行', 210),
    ]);
    expect(autoMergeParagraphs(state).mergedCount).toBe(0);
  });

  it('无可合并行时不产生新状态', () => {
    const state = createPageState([
      wrappedLine('a', '这是一段尚未结束的正文第一行内容', 90),
      wrappedLine('b', '1、这是新开始的列表条目内容', 112),
    ]);
    const result = autoMergeParagraphs(state);
    expect(result.state).toBe(state);
  });
});
