/** 移动端发起草稿纯逻辑：键口径、读写清除与版本失配判定。 */

import {
  isStartFormDraftStale,
  readStartFormDraft,
  removeStartFormDraft,
  startFormDraftKey,
  writeStartFormDraft,
} from '@/views/start/start-form-draft';
import { beforeEach, describe, expect, it } from 'vitest';

const KEY = 'mud:app-dev:start:draft:9007199254740993:9001';

beforeEach(() => {
  window.localStorage.clear();
});

describe('移动端发起草稿读写', () => {
  it('键口径为 mud:${namespace}:start:draft:${definitionId}:${formId}', () => {
    expect(startFormDraftKey('app-dev', '9007199254740993', '9001')).toBe(KEY);
    expect(startFormDraftKey('  ', '1', '2')).toBe('mud:app:start:draft:1:2');
  });

  it('写入后可读回，删除后返回 undefined', () => {
    writeStartFormDraft(KEY, {
      designRevision: '12',
      formData: { name: '张三' },
      formVersionId: '7',
      title: '草稿标题',
      updatedAt: 100,
    });
    expect(readStartFormDraft(KEY)).toEqual({
      designRevision: '12',
      formData: { name: '张三' },
      formVersionId: '7',
      title: '草稿标题',
      updatedAt: 100,
    });

    removeStartFormDraft(KEY);
    expect(readStartFormDraft(KEY)).toBeUndefined();
  });

  it('损坏或结构非法的存储内容被忽略', () => {
    window.localStorage.setItem(KEY, '{oops');
    expect(readStartFormDraft(KEY)).toBeUndefined();
    window.localStorage.setItem(KEY, '[]');
    expect(readStartFormDraft(KEY)).toBeUndefined();
    window.localStorage.setItem(
      KEY,
      JSON.stringify({ formData: 'bad', title: 1, updatedAt: 'x' }),
    );
    expect(readStartFormDraft(KEY)).toEqual({
      formData: {},
      title: '',
      updatedAt: 0,
    });
  });

  it('表单版本不一致才判为旧版本草稿', () => {
    const draft = {
      formData: {},
      formVersionId: '6',
      title: '',
      updatedAt: 0,
    };
    expect(isStartFormDraftStale(draft, '7')).toBe(true);
    expect(isStartFormDraftStale(draft, '6')).toBe(false);
    expect(isStartFormDraftStale(draft)).toBe(false);
    expect(
      isStartFormDraftStale({ ...draft, formVersionId: undefined }, '7'),
    ).toBe(false);
  });
});
