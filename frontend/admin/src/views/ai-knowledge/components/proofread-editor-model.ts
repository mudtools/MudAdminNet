/**
 * OCR 校对页内编辑模型的纯函数 reducer：改 / 并 / 剔 / 补 / 移 / 表格转文本 / 画框补录。
 * 不触碰 Vue 与 DOM，状态变更可单测；基线行 ID 用于推导剔除集合与顺序变更。
 */

import type {
  AiKnowledgeProofreadItem,
  AiKnowledgeProofreadTableLine,
} from '@/api/ai/knowledge/model';

import type { ProofreadBox } from './proofread-box-utils';

import {
  defaultSupplementBox,
  joinLineText,
  mergeScore,
  unionBox,
} from './proofread-box-utils';

export interface ProofreadDraftLine {
  /** 前端行实例键，仅用于 DOM key 与聚焦 */
  clientKey: string;
  itemType: string;
  originGroupKey: null | string;
  originLineIds: string[];
  text: string;
  box: null | ProofreadBox;
  score: null | number;
  origin: string;
  modified: boolean;
  needsReview: boolean;
  lockedKind: null | string;
  convertibleTable: boolean;
  /** 锁定表格块的只读行明细，仅解锁转文本时使用 */
  tableLines?: AiKnowledgeProofreadTableLine[];
}

export interface ProofreadEditorState {
  items: ProofreadDraftLine[];
  /** 基线行 ID 扁平且按页内顺序，用于顺序变更判定与剔除集合推导 */
  baselineSequence: string[];
  manualSeq: number;
}

export type ProofreadEditorAction =
  | { baseline: AiKnowledgeProofreadItem[]; type: 'reset' }
  | { box: ProofreadBox; key: string; type: 'moveBox' }
  | { box: ProofreadBox; type: 'drawInsert' }
  | { box?: null | ProofreadBox; key: string; type: 'insertBelow' }
  | { box?: null | ProofreadBox; type: 'append' }
  | { delta: -1 | 1; key: string; type: 'move' }
  | { groupKey: string; pageHeight: number; type: 'convertTable' }
  | { key: string; text: string; type: 'edit' }
  | { key: string; type: 'mergeNext' }
  | { key: string; type: 'remove' }
  | { text: string; type: 'pastePage' };

/** 基线项转草稿行；保留坐标与置信度，来源标记为 baseline */
export function createPageState(
  baseline: AiKnowledgeProofreadItem[],
): ProofreadEditorState {
  return {
    baselineSequence: baseline.flatMap((item) => item.originLineIds),
    items: baseline.map((item, index) => ({
      box: toBox(item),
      clientKey: `b${index}`,
      convertibleTable: item.convertibleTable,
      itemType: item.itemType,
      lockedKind: item.lockedKind ?? null,
      modified: false,
      needsReview: item.needsReview,
      origin: item.origin,
      originGroupKey: item.originGroupKey ?? null,
      originLineIds: [...item.originLineIds],
      score: item.score ?? null,
      tableLines: item.tableLines?.map((line) => ({ ...line })),
      text: item.text,
    })),
    manualSeq: 0,
  };
}

/** 被剔除的基线行集合：基线全集减去仍被任意行引用的 ID */
export function removedOriginLineIds(state: ProofreadEditorState) {
  const referenced = new Set(state.items.flatMap((item) => item.originLineIds));
  return state.baselineSequence.filter((id) => !referenced.has(id));
}

/** 保留行相对顺序与基线一致且未被重排时为 false；补录行不参与比较 */
export function orderChanged(state: ProofreadEditorState) {
  const kept = new Set(state.items.flatMap((item) => item.originLineIds));
  const keptCurrent = state.items
    .flatMap((item) => item.originLineIds)
    .filter((id) => kept.has(id));
  const keptBaseline = state.baselineSequence.filter((id) => kept.has(id));
  if (keptCurrent.length !== keptBaseline.length) {
    return true;
  }
  return keptCurrent.some((id, index) => id !== keptBaseline[index]);
}

function toBox(item: AiKnowledgeProofreadItem): null | ProofreadBox {
  if (
    item.left == null ||
    item.top == null ||
    item.right == null ||
    item.bottom == null
  ) {
    return null;
  }
  return {
    bottom: item.bottom,
    left: item.left,
    right: item.right,
    top: item.top,
  };
}

function updateItem(
  state: ProofreadEditorState,
  key: string,
  patch: Partial<ProofreadDraftLine>,
): ProofreadDraftLine[] {
  return state.items.map((item) =>
    item.clientKey === key ? { ...item, ...patch } : item,
  );
}

function manualLine(
  key: string,
  box: null | ProofreadBox,
  text = '',
  originGroupKey: null | string = null,
): ProofreadDraftLine {
  return {
    box,
    clientKey: key,
    convertibleTable: false,
    itemType: 'line',
    lockedKind: null,
    modified: true,
    needsReview: false,
    origin: 'manual',
    originGroupKey,
    originLineIds: [],
    score: null,
    text,
  };
}

/** 插入点：按框中心 top 找到首个其框中心在其下方的行；找不到则插到末尾 */
function insertIndex(items: ProofreadDraftLine[], box: null | ProofreadBox) {
  if (!box) {
    return items.length;
  }
  const center = (box.top + box.bottom) / 2;
  const index = items.findIndex((item) => {
    if (!item.box) {
      return false;
    }
    return (item.box.top + item.box.bottom) / 2 > center;
  });
  return index < 0 ? items.length : index;
}

/** 句末标点收尾（含紧跟的右引号/右括号）；以此结尾的行视为段落结束 */
const SentenceEndPattern =
  /(?:[\u3002\uff01\uff1f\uff1b\uff1a!?;:\u2026]|\.)[\u201d\u2019\u300d\u300f\u300b\uff09\u3011\])"']*$/;

/** 列表/编号/章节起始标记：以其开头的行视为新条目而非折行续文 */
const ListStartPattern =
  /^(?:\d+(?:[.\uff0e\u3001)\uff09]|[\uff0e]\d)|[\u4e00\u4e8c\u4e09\u56db\u4e94\u516d\u4e03\u516b\u4e5d\u5341\u767e]+[\u3001.\uff0e)\uff09]|[\uff08(]\d+[)\uff09]|[a-zA-Z][.)]|[\u2022\u00b7\u25aa\u25a0\u25c6\u25cf\u25cb*\-]|\u7b2c[\u4e00\u4e8c\u4e09\u56db\u4e94\u516d\u4e03\u516b\u4e5d\u5341\u767e\d]+[\u7ae0\u8282\u6761\u6b3e\u7bc7])/;

/** 合并可行性所需的页内几何基线：正文行高与行间距中位数 */
interface MergeGeometryStats {
  medianGap: null | number;
  medianHeight: number;
}

function median(values: number[]): null | number {
  if (values.length === 0) {
    return null;
  }
  const sorted = [...values].sort((first, second) => first - second);
  const middle = Math.floor(sorted.length / 2);
  const left = sorted[middle - 1];
  const right = sorted[middle];
  if (sorted.length % 2 === 0 && left !== undefined && right !== undefined) {
    return (left + right) / 2;
  }
  return sorted[middle] ?? null;
}

function isMergeableLine(item: ProofreadDraftLine) {
  return item.itemType === 'line' && item.origin !== 'manual';
}

function geometryStats(items: ProofreadDraftLine[]): MergeGeometryStats {
  const heights: number[] = [];
  const gaps: number[] = [];
  for (let index = 0; index < items.length - 1; index += 1) {
    const head = items[index];
    const tail = items[index + 1];
    if (!head?.box || !tail?.box) {
      continue;
    }
    if (
      !isMergeableLine(head) ||
      !isMergeableLine(tail) ||
      !head.originGroupKey ||
      head.originGroupKey !== tail.originGroupKey
    ) {
      continue;
    }
    const height = head.box.bottom - head.box.top;
    const gap = tail.box.top - head.box.bottom;
    if (height > 0) {
      heights.push(height);
    }
    if (gap >= -2) {
      gaps.push(gap);
    }
  }
  return { medianGap: median(gaps), medianHeight: median(heights) ?? 0 };
}

function horizontalOverlapRatio(head: ProofreadBox, tail: ProofreadBox) {
  const minWidth = Math.min(head.right - head.left, tail.right - tail.left);
  if (!(minWidth > 0)) {
    return 1;
  }
  const overlap =
    Math.min(head.right, tail.right) - Math.max(head.left, tail.left);
  return overlap / minWidth;
}

function isHeadingLike(text: string) {
  return Array.from(text).length <= 16 && !/[\uff0c,\u3001\uff1b;]/.test(text);
}

/** 自动合并判定：同组、非补录、非标题、上一行未收句、下一行非新条目且几何连续 */
function canAutoMerge(
  head: ProofreadDraftLine,
  tail: ProofreadDraftLine,
  next: ProofreadDraftLine | undefined,
  stats: MergeGeometryStats,
) {
  if (!isMergeableLine(head) || !isMergeableLine(tail)) {
    return false;
  }
  if (!head.originGroupKey || head.originGroupKey !== tail.originGroupKey) {
    return false;
  }
  const headText = head.text.trim();
  const tailText = tail.text.trim();
  if (!headText || !tailText) {
    return false;
  }
  if (SentenceEndPattern.test(headText) || ListStartPattern.test(tailText)) {
    return false;
  }
  if (isHeadingLike(headText)) {
    return false;
  }
  if (!head.box || !tail.box) {
    return true;
  }
  if (tail.box.top <= head.box.top) {
    return false;
  }
  if (horizontalOverlapRatio(head.box, tail.box) < 0.2) {
    return false;
  }
  const height = stats.medianHeight || head.box.bottom - head.box.top;
  if (stats.medianGap !== null) {
    const gap = tail.box.top - head.box.bottom;
    if (gap > stats.medianGap + Math.max(6, height * 0.6)) {
      return false;
    }
  }
  // 首行缩进：下一行相对本行明显右缩且后续行回退到左边界，说明本行是新段落首行
  const indentThreshold = Math.max(10, height * 0.8);
  if (
    tail.box.left - head.box.left >= indentThreshold &&
    next?.box &&
    next.box.left < tail.box.left - 4
  ) {
    return false;
  }
  return true;
}

/** 相邻两行合并为一行：文本拼接、框取并集、置信度按字符数加权 */
function mergeLines(
  head: ProofreadDraftLine,
  tail: ProofreadDraftLine,
): ProofreadDraftLine {
  return {
    ...head,
    box: unionBox(head.box, tail.box),
    modified: true,
    needsReview: head.needsReview || tail.needsReview,
    originLineIds: [...new Set([...head.originLineIds, ...tail.originLineIds])],
    score: mergeScore(
      head.score,
      tail.score,
      head.text.length,
      tail.text.length,
    ),
    text: joinLineText(head.text, tail.text),
  };
}

export interface ProofreadAutoMergeResult {
  /** 实际发生的合并次数（每合并一条相邻行计 1） */
  mergedCount: number;
  state: ProofreadEditorState;
}

/** 一键智能合并当前页：保守启发式识别同组折行，无合并时原样返回 state */
export function autoMergeParagraphs(
  state: ProofreadEditorState,
): ProofreadAutoMergeResult {
  const stats = geometryStats(state.items);
  const items: ProofreadDraftLine[] = [];
  let mergedCount = 0;
  for (let index = 0; index < state.items.length; index += 1) {
    const current = state.items[index];
    if (!current) {
      continue;
    }
    const lastIndex = items.length - 1;
    const last = lastIndex >= 0 ? items[lastIndex] : undefined;
    const next = state.items[index + 1];
    if (last && canAutoMerge(last, current, next, stats)) {
      items[lastIndex] = mergeLines(last, current);
      mergedCount += 1;
      continue;
    }
    items.push(current);
  }
  if (mergedCount === 0) {
    return { mergedCount: 0, state };
  }
  return { mergedCount, state: { ...state, items } };
}

function withInserted(
  items: ProofreadDraftLine[],
  line: ProofreadDraftLine,
  box: null | ProofreadBox,
): ProofreadDraftLine[] {
  const next = [...items];
  next.splice(insertIndex(next, box), 0, line);
  return next;
}

export function reduceProofreadEditor(
  state: ProofreadEditorState,
  action: ProofreadEditorAction,
): ProofreadEditorState {
  switch (action.type) {
    case 'append': {
      const box = action.box ?? defaultSupplementBox(null);
      return {
        ...state,
        items: [...state.items, manualLine(`m${state.manualSeq + 1}`, box)],
        manualSeq: state.manualSeq + 1,
      };
    }
    case 'convertTable': {
      const locked = state.items.find(
        (item) =>
          item.itemType === 'lockedSection' &&
          item.convertibleTable &&
          (item.originGroupKey ?? '') === action.groupKey,
      );
      if (!locked) {
        return state;
      }
      const source = locked.tableLines ?? [];
      const rows = source.length
        ? source.map((line) => ({ score: line.score ?? null, text: line.text }))
        : locked.text.split('\n').map((text) => ({ score: null, text }));
      // 草稿行只保留归一化后的 box，不能按接口顶层坐标再取一次（否则恒为空、框全部丢失）
      const box = locked.box;
      // 展开行认领原锁定组：重放时按组归位，避免基线兜底把该组文本再输出一遍
      const rowOriginGroupKey = locked.originGroupKey ?? null;
      const maxTop = Math.max(0, action.pageHeight - 24);
      const expanded: ProofreadDraftLine[] = rows.map((row, offset) => {
        const top = Math.min((box?.top ?? 0) + offset * 24, maxTop);
        return {
          ...manualLine(
            `m${state.manualSeq + 1 + offset}`,
            null,
            row.text,
            rowOriginGroupKey,
          ),
          box: box
            ? {
                bottom: top + 24,
                left: box.left ?? 0,
                right: box.right ?? 0,
                top,
              }
            : null,
          score: row.score,
        };
      });
      const items = state.items.flatMap((item) =>
        item.clientKey === locked.clientKey ? expanded : [item],
      );
      return {
        ...state,
        items,
        manualSeq: state.manualSeq + expanded.length,
      };
    }
    case 'drawInsert': {
      const line = manualLine(`m${state.manualSeq + 1}`, action.box);
      return {
        ...state,
        items: withInserted(state.items, line, action.box),
        manualSeq: state.manualSeq + 1,
      };
    }
    case 'edit': {
      return {
        ...state,
        items: updateItem(state, action.key, {
          modified: true,
          needsReview: false,
          text: action.text.trim(),
        }),
      };
    }
    case 'insertBelow': {
      const index = state.items.findIndex(
        (item) => item.clientKey === action.key,
      );
      const reference = index >= 0 ? state.items[index] : undefined;
      const box =
        action.box ??
        (reference?.box
          ? defaultSupplementBox(reference.box)
          : defaultSupplementBox(null));
      const line = manualLine(`m${state.manualSeq + 1}`, box);
      const items = [...state.items];
      items.splice(index < 0 ? items.length : index + 1, 0, line);
      return { ...state, items, manualSeq: state.manualSeq + 1 };
    }
    case 'mergeNext': {
      const index = state.items.findIndex(
        (item) => item.clientKey === action.key,
      );
      if (index < 0 || index + 1 >= state.items.length) {
        return state;
      }
      const head = state.items[index];
      const tail = state.items[index + 1];
      if (!head || !tail) {
        return state;
      }
      // 锁定块是不可编辑单元：只读卡片不得被合并、吸收或拆散
      if (
        head.itemType === 'lockedSection' ||
        tail.itemType === 'lockedSection'
      ) {
        return state;
      }
      const merged = mergeLines(head, tail);
      const items = [
        ...state.items.slice(0, index),
        merged,
        ...state.items.slice(index + 2),
      ];
      return { ...state, items };
    }
    case 'move': {
      const index = state.items.findIndex(
        (item) => item.clientKey === action.key,
      );
      const target = index + action.delta;
      if (index < 0 || target < 0 || target >= state.items.length) {
        return state;
      }
      const items = [...state.items];
      const source = items[index];
      const destination = items[target];
      if (!source || !destination) {
        return state;
      }
      // 锁定块位置固定：可编辑行只能在同区段内换序，禁止跨越锁定块
      if (
        source.itemType === 'lockedSection' ||
        destination.itemType === 'lockedSection'
      ) {
        return state;
      }
      items[index] = destination;
      items[target] = source;
      return { ...state, items };
    }
    case 'moveBox':
      return {
        ...state,
        items: updateItem(state, action.key, { box: action.box }),
      };
    case 'pastePage': {
      const lines = action.text
        .split('\n')
        .map((part) => part.trim())
        .filter(Boolean);
      let items = state.items;
      let manualSeq = state.manualSeq;
      for (const text of lines) {
        manualSeq += 1;
        items = withInserted(
          items,
          manualLine(`m${manualSeq}`, null, text),
          null,
        );
      }
      return { ...state, items, manualSeq };
    }
    case 'remove':
      return {
        ...state,
        items: state.items.filter((item) => item.clientKey !== action.key),
      };
    case 'reset':
      return createPageState(action.baseline);
    default:
      return state;
  }
}
