import type {
  AgentDraftApi,
  AgentDraftForm,
} from '../composables/agent-draft-context';

import { mount } from '@vue/test-utils';
import { defineComponent, h, KeepAlive, nextTick, reactive, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useAgentAutosave } from '../composables/use-agent-autosave';

vi.mock('vue-router', () => ({
  onBeforeRouteLeave: () => {},
}));

const warning = vi.hoisted(() => vi.fn());

function createHarness(dirty = true) {
  const form = reactive({
    agentKey: 'support-agent',
    name: '客服助手',
  }) as AgentDraftForm;
  const dirtyRef = ref(dirty);
  const saveDraft = vi.fn();
  const draft = {
    dirty: dirtyRef,
    loading: ref(false),
    saving: ref(false),
    saveDraft,
  } as unknown as AgentDraftApi;
  const onCreated = vi.fn().mockResolvedValue(undefined);
  const apiRef: { value?: ReturnType<typeof useAgentAutosave> } = {};

  const Harness = defineComponent({
    setup() {
      apiRef.value = useAgentAutosave(form, draft, {
        canAutosave: () =>
          form.name.trim().length > 0 && form.agentKey.trim().length > 0,
        onCreated,
        t: (key) => key,
      });
      return () => null;
    },
  });

  const wrapper = mount(Harness);
  return {
    api: apiRef.value as ReturnType<typeof useAgentAutosave>,
    dirty: dirtyRef,
    draft,
    form,
    onCreated,
    saveDraft,
    wrapper,
  };
}

describe('智能体编辑页自动保存', () => {
  beforeEach(() => {
    vi.useFakeTimers();
    vi.clearAllMocks();
    Object.defineProperty(window, 'message', {
      configurable: true,
      value: { error: vi.fn(), success: vi.fn(), warning },
    });
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('表单变更后 1.5 秒防抖保存并回写已保存状态', async () => {
    const { api, dirty, form, saveDraft, wrapper } = createHarness();
    saveDraft.mockImplementation(async () => {
      dirty.value = false;
      return {
        agentId: 'agent-1',
        conflict: false,
        created: false,
        ok: true,
      };
    });

    form.name = '客服助手2';
    await wrapper.vm.$nextTick();
    expect(api.saveState.value).toBe('unsaved');
    expect(saveDraft).not.toHaveBeenCalled();

    await vi.advanceTimersByTimeAsync(1500);
    expect(saveDraft).toHaveBeenCalledTimes(1);
    expect(saveDraft).toHaveBeenCalledWith({ validate: false });
    expect(api.saveState.value).toBe('saved');
  });

  it('保存成功但表单在途仍有改动时保持未保存并再次调度保存', async () => {
    const { api, form, saveDraft, wrapper } = createHarness();
    saveDraft.mockResolvedValue({
      agentId: 'agent-1',
      conflict: false,
      created: false,
      ok: true,
    });

    form.name = '客服助手2';
    await wrapper.vm.$nextTick();
    await vi.advanceTimersByTimeAsync(1500);
    expect(saveDraft).toHaveBeenCalledTimes(1);
    expect(api.saveState.value).toBe('unsaved');

    await vi.advanceTimersByTimeAsync(1500);
    expect(saveDraft).toHaveBeenCalledTimes(2);
  });

  it('并发冲突后停止自动保存并提示，不静默覆盖', async () => {
    const { api, form, saveDraft, wrapper } = createHarness();
    saveDraft.mockResolvedValue({ conflict: true, created: false, ok: false });

    form.name = '客服助手2';
    await wrapper.vm.$nextTick();
    await vi.advanceTimersByTimeAsync(1500);

    expect(saveDraft).toHaveBeenCalledTimes(1);
    expect(api.saveState.value).toBe('conflict');
    expect(warning).toHaveBeenCalledWith(
      'pages.ai.agent.editorSaveStatusConflict',
    );

    await api.flushAutosave();
    expect(saveDraft).toHaveBeenCalledTimes(1);
  });

  it('并发冲突后修改表单不得恢复自动保存，手动保存可自愈', async () => {
    const { api, dirty, form, saveDraft, wrapper } = createHarness();
    saveDraft.mockResolvedValue({ conflict: true, created: false, ok: false });

    form.name = '客服助手2';
    await wrapper.vm.$nextTick();
    await vi.advanceTimersByTimeAsync(1500);
    expect(saveDraft).toHaveBeenCalledTimes(1);
    expect(api.saveState.value).toBe('conflict');

    form.name = '冲突后继续编辑';
    await wrapper.vm.$nextTick();
    await vi.advanceTimersByTimeAsync(1500);
    expect(saveDraft).toHaveBeenCalledTimes(1);
    expect(api.saveState.value).toBe('conflict');

    saveDraft.mockImplementation(async () => {
      dirty.value = false;
      return { conflict: false, created: false, ok: true };
    });
    await api.performSave(true);
    expect(saveDraft).toHaveBeenCalledTimes(2);
    expect(api.saveState.value).toBe('saved');
  });

  it('新建首次保存成功后通知路由替换为正式编辑地址', async () => {
    const { api, dirty, draft, saveDraft, onCreated } = createHarness();
    saveDraft.mockImplementation(async () => {
      dirty.value = false;
      return {
        agentId: 'agent-9',
        conflict: false,
        created: true,
        ok: true,
      };
    });

    const outcome = await api.performSave(true);

    expect(outcome).toMatchObject({ agentId: 'agent-9', ok: true });
    expect(onCreated).toHaveBeenCalledWith(outcome);
    expect(draft.saving.value).toBe(false);
    expect(api.saveState.value).toBe('saved');
  });

  it('保存返回明确失败结果，不返回 undefined', async () => {
    const { api, saveDraft } = createHarness();
    saveDraft.mockResolvedValue({ conflict: false, created: false, ok: false });

    const outcome = await api.performSave(true);

    expect(outcome).toEqual({ conflict: false, created: false, ok: false });
    expect(api.saveState.value).toBe('failed');
  });

  it('KeepAlive 停用期间表单变化不调度自动保存', async () => {
    const form = reactive({
      agentKey: 'support-agent',
      name: '客服助手',
    }) as AgentDraftForm;
    const dirtyRef = ref(false);
    const saveDraft = vi.fn();
    const draft = {
      dirty: dirtyRef,
      loading: ref(false),
      saving: ref(false),
      saveDraft,
    } as unknown as AgentDraftApi;
    const show = ref(true);
    const Harness = defineComponent({
      setup() {
        useAgentAutosave(form, draft, {
          canAutosave: () => true,
          t: (key) => key,
        });
        return () => null;
      },
    });
    const Host = defineComponent({
      setup() {
        return () => h(KeepAlive, {}, [show.value ? h(Harness) : null]);
      },
    });
    mount(Host);
    await nextTick();
    show.value = false;
    await nextTick();
    dirtyRef.value = true;
    form.name = '停用页修改';
    await nextTick();
    await vi.advanceTimersByTimeAsync(1500);
    expect(saveDraft).not.toHaveBeenCalled();
  });

  it('保存返回失败（非冲突）时进入 failed 状态且不提示冲突', async () => {
    const { api, form, saveDraft, wrapper } = createHarness();
    saveDraft.mockResolvedValue({ conflict: false, created: false, ok: false });

    form.name = '客服助手2';
    await wrapper.vm.$nextTick();
    await vi.advanceTimersByTimeAsync(1500);

    expect(saveDraft).toHaveBeenCalledTimes(1);
    expect(api.saveState.value).toBe('failed');
    expect(warning).not.toHaveBeenCalled();
  });
});
