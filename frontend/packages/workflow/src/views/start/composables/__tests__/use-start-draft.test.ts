import type { StartableDefinition } from '../../../../core/index.js';

import { mount } from '@vue/test-utils';
import { defineComponent, h, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useStartDraft } from '../use-start-draft.js';

const message = vi.hoisted(() => ({
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('antdv-next', () => ({ message }));

const definition = {
  definitionId: '9007199254740992',
  flowName: '请假申请',
  formId: '9007199254740993',
} as unknown as StartableDefinition;

const key = 'workflow-test:start:draft:9007199254740992:9007199254740993';

function createDraftState(
  options: {
    applyDraft?: (draft: {
      formData: Record<string, unknown>;
      title: string;
    }) => void;
    formVersionId?: string;
    onNoDraft?: () => void;
    title?: string;
  } = {},
) {
  const title = ref(options.title ?? '标题');
  const formData = ref<Record<string, unknown>>({ amount: 1 });
  const state = useStartDraft({
    applyDraft: options.applyDraft ?? vi.fn(),
    definition: () => definition,
    formData: () => formData.value,
    formVersionId: () => options.formVersionId ?? 'v1',
    hasSuccess: () => false,
    onNoDraft: options.onNoDraft ?? vi.fn(),
    storageNamespace: 'workflow-test',
    title: () => title.value,
  });
  return { formData, state, title };
}

beforeEach(() => {
  localStorage.clear();
  vi.clearAllMocks();
  vi.useFakeTimers();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('本地草稿状态机', () => {
  it('输入后防抖落盘，多次修改只写一次', () => {
    const { state } = createDraftState();

    state.markDirty();
    vi.advanceTimersByTime(200);
    state.markDirty();
    vi.advanceTimersByTime(399);
    expect(localStorage.getItem(key)).toBeNull();

    vi.advanceTimersByTime(1);
    const stored = JSON.parse(localStorage.getItem(key) ?? '{}');
    expect(stored).toMatchObject({
      formData: { amount: 1 },
      formVersionId: 'v1',
      title: '标题',
    });
  });

  it('手动保存立即写入并提示', () => {
    const { state } = createDraftState();

    state.saveDraftNow();

    expect(JSON.parse(localStorage.getItem(key) ?? '{}').title).toBe('标题');
    expect(state.draftOpen.value).toBe(false);
    expect(message.success).toHaveBeenCalledWith('草稿已保存');
  });

  it('表单版本未就绪时手动保存不落盘并给出提示', () => {
    const { state } = createDraftState({ formVersionId: '' });

    state.saveDraftNow();

    expect(localStorage.getItem(key)).toBeNull();
    expect(message.warning).toHaveBeenCalledWith(
      '表单尚未加载完成，暂无法保存草稿',
    );
  });

  it('无草稿检查时清理上一次的草稿提示态', () => {
    const onNoDraft = vi.fn();
    localStorage.setItem(
      key,
      JSON.stringify({
        formData: { amount: 9 },
        formVersionId: 'v1',
        title: '旧标题',
        updatedAt: 1,
      }),
    );
    const { state } = createDraftState({ onNoDraft });
    state.inspectDraft();
    expect(state.draft.value?.title).toBe('旧标题');

    localStorage.clear();
    state.inspectDraft();

    expect(state.draft.value).toBeUndefined();
    expect(state.draftStale.value).toBe(false);
    expect(state.draftOpen.value).toBe(false);
    expect(onNoDraft).toHaveBeenCalledOnce();
  });

  it('详情到位无草稿时回调重置，有草稿时提示恢复', () => {
    const onNoDraft = vi.fn();
    const { state } = createDraftState({ onNoDraft });

    state.inspectDraft();
    expect(onNoDraft).toHaveBeenCalledOnce();
    expect(state.draftOpen.value).toBe(false);

    localStorage.setItem(
      key,
      JSON.stringify({
        formData: { amount: 9 },
        formVersionId: 'v1',
        title: '旧标题',
        updatedAt: 1,
      }),
    );
    state.inspectDraft();
    expect(state.draftOpen.value).toBe(true);
    expect(state.draftStale.value).toBe(false);
    expect(state.draft.value?.title).toBe('旧标题');
  });

  it('版本失配草稿先进入确认模式，确认后才恢复', () => {
    const applyDraft = vi.fn();
    localStorage.setItem(
      key,
      JSON.stringify({
        formData: { amount: 9 },
        formVersionId: 'old-version',
        title: '旧标题',
        updatedAt: 1,
      }),
    );
    const { state } = createDraftState({ applyDraft, formVersionId: 'v2' });

    state.inspectDraft();
    expect(state.draftStale.value).toBe(true);

    state.continueDraft();
    expect(state.draftMode.value).toBe('confirm');
    expect(applyDraft).not.toHaveBeenCalled();

    state.continueDraft();
    expect(applyDraft).toHaveBeenCalledWith(
      expect.objectContaining({ title: '旧标题' }),
    );
    expect(state.draftOpen.value).toBe(false);
  });

  it('删除草稿会清理本地存储并关闭弹层', () => {
    localStorage.setItem(
      key,
      JSON.stringify({
        formData: {},
        formVersionId: 'v1',
        title: '旧标题',
        updatedAt: 1,
      }),
    );
    const { state } = createDraftState();
    state.inspectDraft();
    expect(state.draftOpen.value).toBe(true);

    state.discardDraft();

    expect(state.draftOpen.value).toBe(false);
    expect(state.draft.value).toBeUndefined();
    expect(state.draftStale.value).toBe(false);
    expect(localStorage.getItem(key)).toBeNull();
  });

  it('组件卸载时立即落盘尚未到期的草稿', () => {
    let state: ReturnType<typeof createDraftState>['state'] | undefined;
    const wrapper = mount(
      defineComponent({
        setup() {
          const draftState = createDraftState({ title: '卸载前' });
          state = draftState.state;
          draftState.state.markDirty();
          return () => h('div');
        },
      }),
    );

    wrapper.unmount();

    const stored = localStorage.getItem(key);
    expect(JSON.parse(stored ?? '{}').title).toBe('卸载前');
    vi.advanceTimersByTime(400);
    expect(localStorage.getItem(key)).toBe(stored);
    expect(state?.saveDraft()).toBe(false);
  });
});
