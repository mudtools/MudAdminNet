import type { AiKnowledgeProofreadItem } from '@/api/ai/knowledge/model';

import type { Ref } from 'vue';

import { ref } from 'vue';

import { BusinessException } from '@mud/contracts/http';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  isProofreadVersionConflict,
  useProofreadDraftSync,
} from '../use-proofread-draft-sync';

const api = vi.hoisted(() => ({
  aiKnowledgeProofreadSavePage: vi.fn(),
  toProofreadSavePayload: vi.fn((version: number, items: unknown[]) => ({
    items,
    version,
  })),
}));
vi.mock('@/api/ai/knowledge', () => api);

function item(lineId: number, text: string): AiKnowledgeProofreadItem {
  return {
    bottom: null,
    convertibleTable: false,
    itemType: 'line',
    left: null,
    lockedKind: null,
    modified: false,
    needsReview: false,
    origin: 'machine',
    originGroupKey: null,
    originLineIds: [String(lineId)],
    right: null,
    score: 0.9,
    tableLines: null,
    text,
    top: null,
  };
}

function createSync() {
  const knowledgeId = ref('k1') as Ref<string>;
  const documentId = ref('100') as Ref<string>;
  const version = ref(5);
  const sync = useProofreadDraftSync({
    documentId,
    getVersion: () => version.value,
    knowledgeId,
    onSaved: (_page, next) => {
      version.value = next;
    },
    setVersion: (next) => {
      version.value = next;
    },
  });
  return { documentId, knowledgeId, sync, version };
}

beforeEach(() => {
  vi.clearAllMocks();
  vi.useFakeTimers();
  api.aiKnowledgeProofreadSavePage.mockResolvedValue({ version: 6 });
});

afterEach(() => {
  vi.useRealTimers();
});

describe('isProofreadVersionConflict', () => {
  it('只认后端稳定错误码 PROOFREAD_VERSION_CONFLICT', () => {
    expect(
      isProofreadVersionConflict(
        new BusinessException(
          601,
          '校对草稿版本已变化',
          'PROOFREAD_VERSION_CONFLICT',
        ),
      ),
    ).toBe(true);
    expect(
      isProofreadVersionConflict(new BusinessException(601, '其他冲突')),
    ).toBe(false);
    expect(isProofreadVersionConflict(new Error('版本已过期'))).toBe(false);
  });
});

describe('useProofreadDraftSync', () => {
  it('脏页 1.5s 防抖自动保存并回写最新版本', async () => {
    const { sync, version } = createSync();
    sync.rememberPage(
      1,
      // 该函数只读取 state.items / originLineIds 等字段构造保存项
      {
        items: [
          {
            box: null,
            clientKey: 'b0',
            convertibleTable: false,
            itemType: 'line',
            lockedKind: null,
            modified: true,
            needsReview: false,
            origin: 'machine',
            originGroupKey: null,
            originLineIds: ['g0l0'],
            score: 0.9,
            tableLines: null,
            text: '修正后',
          },
        ],
        manualSeq: 0,
      } as never,
      [item(1, '原文')],
    );

    sync.markDirty(1);
    expect(api.aiKnowledgeProofreadSavePage).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(1500);
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(1);
    expect(version.value).toBe(6);
  });

  it('flush 立即落库脏页且不重复保存干净页', async () => {
    const { sync, version } = createSync();
    sync.rememberPage(1, { items: [], manualSeq: 0 } as never, [
      item(1, '原文'),
    ]);
    sync.rememberPage(2, { items: [], manualSeq: 0 } as never, [
      item(2, '第二页'),
    ]);

    sync.markDirty(1);
    await sync.flush();
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(1);
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledWith(
      'k1',
      '100',
      1,
      expect.objectContaining({ version: 5 }),
    );
    expect(sync.dirtyPages()).toEqual([]);
    expect(version.value).toBe(6);
  });

  it('保存失败后 saving 收敛为 false 且保留脏页，重试成功才清脏', async () => {
    const { sync } = createSync();
    sync.rememberPage(1, { items: [], manualSeq: 0 } as never, [
      item(1, '原文'),
    ]);
    api.aiKnowledgeProofreadSavePage.mockRejectedValueOnce(new Error('boom'));

    sync.markDirty(1);
    await sync.flush();

    expect(sync.saving.value).toBe(false);
    expect(sync.dirtyPages()).toEqual([1]);

    await sync.flush();

    expect(sync.saving.value).toBe(false);
    expect(sync.dirtyPages()).toEqual([]);
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(2);
  });

  it('保存期间再次编辑时旧响应不清脏，下一轮保存最新内容', async () => {
    const { sync } = createSync();
    let resolveSave: ((value: { version: number }) => void) | undefined;
    api.aiKnowledgeProofreadSavePage.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveSave = resolve;
        }),
    );
    sync.rememberPage(1, { items: [], manualSeq: 0 } as never, [
      item(1, '原文'),
    ]);
    sync.markDirty(1);

    const flushing = sync.flush();
    expect(sync.saving.value).toBe(true);
    // 让队列中的保存任务启动并拿到挂起的请求
    await Promise.resolve();
    await Promise.resolve();

    sync.markDirty(1);
    resolveSave?.({ version: 6 });
    await flushing;

    expect(sync.saving.value).toBe(false);
    expect(sync.dirtyPages()).toEqual([1]);

    await sync.flush();
    expect(sync.dirtyPages()).toEqual([]);
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(2);
  });

  it('clear 后在途保存的回调不再触发', async () => {
    const onSaved = vi.fn();
    const onSaveFailed = vi.fn();
    const version = ref(5);
    const sync = useProofreadDraftSync({
      documentId: ref('100') as Ref<string>,
      getVersion: () => version.value,
      knowledgeId: ref('k1') as Ref<string>,
      onSaveFailed,
      onSaved,
      setVersion: (next) => {
        version.value = next;
      },
    });
    let rejectSave: ((error: Error) => void) | undefined;
    api.aiKnowledgeProofreadSavePage.mockImplementationOnce(
      () =>
        new Promise((_resolve, reject) => {
          rejectSave = reject;
        }),
    );
    sync.rememberPage(1, { items: [], manualSeq: 0 } as never, [
      item(1, '原文'),
    ]);
    sync.markDirty(1);

    const flushing = sync.flush();
    // 让队列中的保存任务启动并拿到挂起的请求
    await Promise.resolve();
    await Promise.resolve();
    sync.clear();
    rejectSave?.(new Error('boom'));
    await flushing;

    expect(onSaveFailed).not.toHaveBeenCalled();
    expect(onSaved).not.toHaveBeenCalled();
    expect(sync.saving.value).toBe(false);
  });

  it('多页保存部分失败时不清失败提示，全部落盘后才回调成功', async () => {
    const onSaved = vi.fn();
    const onSaveFailed = vi.fn();
    const sync = useProofreadDraftSync({
      documentId: ref('100') as Ref<string>,
      getVersion: () => 5,
      knowledgeId: ref('k1') as Ref<string>,
      onSaveFailed,
      onSaved,
      setVersion: vi.fn(),
    });
    sync.rememberPage(1, { items: [], manualSeq: 0 } as never, [
      item(1, '第一页'),
    ]);
    sync.rememberPage(2, { items: [], manualSeq: 0 } as never, [
      item(2, '第二页'),
    ]);
    api.aiKnowledgeProofreadSavePage.mockRejectedValueOnce(new Error('boom'));
    sync.markDirty(1);
    sync.markDirty(2);

    await sync.flush();
    expect(onSaveFailed).toHaveBeenCalledTimes(1);
    expect(onSaved).not.toHaveBeenCalled();
    expect(sync.dirtyPages()).toEqual([1]);

    await sync.flush();
    expect(sync.dirtyPages()).toEqual([]);
    expect(onSaved).toHaveBeenCalledTimes(1);
  });

  it('forgetPage 丢弃待保存页，在途保存响应不再回写', async () => {
    const onSaved = vi.fn();
    const version = ref(5);
    const sync = useProofreadDraftSync({
      documentId: ref('100') as Ref<string>,
      getVersion: () => version.value,
      knowledgeId: ref('k1') as Ref<string>,
      onSaved,
      setVersion: (next) => {
        version.value = next;
      },
    });
    let resolveSave: ((value: { version: number }) => void) | undefined;
    api.aiKnowledgeProofreadSavePage.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveSave = resolve;
        }),
    );
    sync.rememberPage(1, { items: [], manualSeq: 0 } as never, [
      item(1, '原文'),
    ]);
    sync.markDirty(1);
    const flushing = sync.flush();
    await Promise.resolve();
    await Promise.resolve();

    sync.forgetPage(1);
    expect(sync.dirtyPages()).toEqual([]);
    resolveSave?.({ version: 9 });
    await flushing;

    expect(version.value).toBe(5);
    expect(onSaved).not.toHaveBeenCalled();
  });
});
