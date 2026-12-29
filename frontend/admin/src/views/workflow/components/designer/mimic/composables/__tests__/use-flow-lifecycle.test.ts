import type { DefJson } from '@mud/contracts/workflow';
import type { FlowDocument } from '@mud/workflow/core';

import type { ComputedRef, Ref } from 'vue';

import { flushPromises, mount } from '@vue/test-utils';
import { computed, defineComponent, ref } from 'vue';

import { handlerFeedback, queryDefById } from '@/api/workflow/designer';
import { flowFormFields } from '@/api/workflow/form';
import { createEmptyDocument, serializeDocument } from '@mud/workflow/core';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useFlowDefinition } from '../use-flow-definition';
import { useFlowDocument } from '../use-flow-document';
import { draftKey } from '../use-flow-draft';
import { useFlowLifecycle } from '../use-flow-lifecycle';

vi.mock('@/api/workflow/designer', () => ({
  handlerFeedback: vi.fn(),
  queryDefById: vi.fn(),
}));

vi.mock('@/api/workflow/form', () => ({
  flowFormFields: vi.fn(),
}));

vi.mock('antdv-next', () => ({
  Modal: { confirm: vi.fn() },
}));

interface LifecycleRefs {
  activeDraftKey: Ref<string>;
  dirty: ComputedRef<boolean>;
  disabled: ComputedRef<boolean>;
  document: Ref<FlowDocument>;
  draftReady: Ref<boolean>;
  panelOpen: Ref<boolean>;
  previewOpen: Ref<boolean>;
  problemOpen: Ref<boolean>;
}

const mountedWrappers: Array<ReturnType<typeof mount>> = [];

function lifecycleSetup(disabled = false) {
  const flow = useFlowDocument();
  const refs: LifecycleRefs = {
    activeDraftKey: ref(''),
    dirty: flow.dirty,
    disabled: computed(() => disabled),
    document: flow.document,
    draftReady: ref(true),
    panelOpen: ref(false),
    previewOpen: ref(false),
    problemOpen: ref(false),
  };
  const notify = vi.fn();
  const t = (key: string, args?: Record<string, unknown>) =>
    args ? `${key}:${JSON.stringify(args)}` : key;
  let api!: ReturnType<typeof useFlowLifecycle>;
  const wrapper = mount(
    defineComponent({
      setup() {
        api = useFlowLifecycle({ ...refs, notify, snapshot: flow.snapshot, t });
        return () => null;
      },
    }),
  );
  mountedWrappers.push(wrapper);
  return { api, flow, notify, refs, t };
}

afterEach(() => {
  vi.useRealTimers();
  localStorage.clear();
  while (mountedWrappers.length > 0) {
    const wrapper = mountedWrappers.pop();
    wrapper?.unmount();
  }
});

describe('流程生命周期：字段目录、草稿与离开确认', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  it('在线表单字段目录按 formId/formVersionId 加载，失败降级为错误文案', async () => {
    vi.useRealTimers();
    const { api, refs } = lifecycleSetup();
    refs.document.value.formBinding = {
      kind: 'ONLINE',
      formId: 'form-1',
      formVersionId: 'ver-1',
    };
    vi.mocked(flowFormFields).mockResolvedValue([
      { code: 'day', name: '天数', type: 'number' },
    ] as never);
    await flushPromises();
    expect(flowFormFields).toHaveBeenCalledWith('form-1', 'ver-1');
    expect(api.fieldDescriptors.value).toHaveLength(1);
    expect(api.fieldCatalogLoading.value).toBe(false);

    const failed = lifecycleSetup();
    failed.refs.document.value.formBinding = {
      kind: 'ONLINE',
      formId: 'form-2',
      formVersionId: 'ver-2',
    };
    vi.mocked(flowFormFields).mockRejectedValue(new Error('目录不可用'));
    await flushPromises();
    expect(failed.api.fieldCatalogError.value).toContain('目录不可用');
  });

  it('ONLINE 未选精确版本时字段目录保持未就绪，不误判为空目录', async () => {
    vi.useRealTimers();
    const { api, refs } = lifecycleSetup();
    refs.document.value.formBinding = {
      kind: 'ONLINE',
      formId: 'form-1',
      formVersionId: '',
    };
    await flushPromises();
    expect(api.fieldDescriptors.value).toBeUndefined();
    expect(api.fieldCatalogLoading.value).toBe(false);
  });

  it('BUSINESS 缺描述符或描述符非法时字段目录保持未就绪', async () => {
    vi.useRealTimers();
    const { api, refs } = lifecycleSetup();
    refs.document.value.formBinding = {
      kind: 'BUSINESS',
      route: '/workflow/leave',
    };
    await flushPromises();
    expect(api.fieldDescriptors.value).toBeUndefined();

    refs.document.value.startExt = { BusinessFormDescriptor: '{bad' };
    await flushPromises();
    expect(api.fieldDescriptors.value).toBeUndefined();
  });

  it('模式切换后清理残留业务描述符', async () => {
    vi.useRealTimers();
    const { refs } = lifecycleSetup();
    refs.document.value.formBinding = { kind: 'BUSINESS', route: 'leave' };
    refs.document.value.startExt = {
      BusinessFormDescriptor: JSON.stringify({ fields: [] }),
    };
    await flushPromises();
    refs.document.value.formBinding = null;
    await flushPromises();
    expect(
      refs.document.value.startExt?.BusinessFormDescriptor,
    ).toBeUndefined();
  });

  it('文档变化 1 秒防抖写入本地草稿，卸载时清理定时器', async () => {
    vi.useRealTimers();
    const { flow, refs } = lifecycleSetup();
    refs.activeDraftKey.value = draftKey('def-1', 'demo');
    flow.commit((draft) => {
      draft.flowName = '草稿名';
    });
    const storageKey = draftKey('def-1', 'demo');
    await new Promise((resolve) => setTimeout(resolve, 999));
    expect(localStorage.getItem(storageKey)).toBeNull();
    await new Promise((resolve) => setTimeout(resolve, 300));
    const raw = localStorage.getItem(storageKey);
    if (!raw) throw new Error('草稿未写入本地存储');
    expect(JSON.parse(raw).snapshot).toContain('草稿名');
  });

  it('保存回写 revision 后不重写草稿，后续真实编辑仍会落草稿', async () => {
    vi.useRealTimers();
    const { api, flow, refs } = lifecycleSetup();
    const storageKey = draftKey('def-1', 'demo');
    refs.activeDraftKey.value = storageKey;

    // 模拟保存成功：先回写 revision，再记录已持久化快照（watch 尚未 flush）
    flow.commit((draft) => {
      draft.designRevision = '8';
    });
    api.markPersistedSnapshot();
    await new Promise((resolve) => setTimeout(resolve, 1200));
    expect(localStorage.getItem(storageKey)).toBeNull();

    // 之后的用户编辑内容与已保存不一致，草稿照常写入
    flow.commit((draft) => {
      draft.flowName = '新改动';
    });
    await new Promise((resolve) => setTimeout(resolve, 1200));
    const raw = localStorage.getItem(storageKey);
    if (!raw) throw new Error('真实编辑未写入本地草稿');
    expect(JSON.parse(raw).snapshot).toContain('新改动');
  });

  it('脏文档触发 beforeunload 拦截，干净文档不拦截', async () => {
    vi.useRealTimers();
    const { flow } = lifecycleSetup();
    const event = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(event);
    expect(event.defaultPrevented).toBe(false);

    flow.commit((draft) => {
      draft.flowName = '未保存';
    });
    const dirtyEvent = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(dirtyEvent);
    expect(dirtyEvent.defaultPrevented).toBe(true);
  });

  it('Escape 优先级：面板 > 问题面板 > 预览', () => {
    vi.useRealTimers();
    const { refs } = lifecycleSetup();
    refs.panelOpen.value = true;
    refs.problemOpen.value = true;
    refs.previewOpen.value = true;
    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(refs.panelOpen.value).toBe(false);
    expect(refs.problemOpen.value).toBe(true);

    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(refs.problemOpen.value).toBe(false);
    expect(refs.previewOpen.value).toBe(true);

    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(refs.previewOpen.value).toBe(false);
  });
});

function makeDef(): DefJson {
  const document = createEmptyDocument();
  document.id = 'def-load';
  document.flowCode = 'demo_leave';
  document.flowName = '请假申请';
  document.designRevision = '7';
  const def = serializeDocument(document);
  return { ...def, categoryList: [], formPathList: [] } as DefJson;
}

describe('定义加载与名称映射（S-F4 生命周期配套）', () => {
  beforeEach(() => {
    vi.mocked(queryDefById).mockReset();
    vi.mocked(handlerFeedback).mockReset();
  });

  it('加载定义后填充原始定义、分类/表单路径与名称映射', async () => {
    vi.mocked(queryDefById).mockResolvedValue(makeDef() as never);
    vi.mocked(handlerFeedback).mockResolvedValue([
      { handlerName: '张三', storageId: '${initiator}' },
    ] as never);

    const flow = useFlowDocument();
    const baseline = ref('');
    const previewDocument = ref(null);
    const previewOpen = ref(false);
    const previewStepId = ref(null);
    const previewStatusText = ref('');
    const definitionId = computed(() => 'def-load');
    const disabled = computed(() => false);
    let api!: ReturnType<typeof useFlowDefinition>;
    mount(
      defineComponent({
        setup() {
          api = useFlowDefinition({
            baselineSet: (text) => {
              baseline.value = text;
            },
            definitionId,
            disabled,
            document: flow.document,
            load: flow.load,
            loadError: ref(''),
            notify: vi.fn(),
            previewDocument,
            previewOpen,
            previewStepId,
            previewStatusText,
            snapshot: flow.snapshot,
            t: (key: string) => key,
          });
          return () => null;
        },
      }),
    );
    await flushPromises();

    expect(api.loading.value).toBe(false);
    expect(api.originalDef.value?.id).toBe('def-load');
    expect(flow.document.value.flowName).toBe('请假申请');
    expect(api.nameMap.value['${initiator}']).toBe('张三');
    expect(api.activeDraftKey.value).toContain('def-load');
    expect(api.draftReady.value).toBe(true);
  });

  it('加载失败写入可读错误并保持 loading 关闭', async () => {
    vi.mocked(queryDefById).mockRejectedValue(new Error('网络异常'));
    const flow = useFlowDocument();
    const loadError = ref('');
    let api!: ReturnType<typeof useFlowDefinition>;
    mount(
      defineComponent({
        setup() {
          api = useFlowDefinition({
            baselineSet: vi.fn(),
            definitionId: computed(() => 'missing'),
            disabled: computed(() => false),
            document: flow.document,
            load: flow.load,
            loadError,
            notify: vi.fn(),
            previewDocument: ref(null),
            previewOpen: ref(false),
            previewStepId: ref(null),
            previewStatusText: ref(''),
            snapshot: flow.snapshot,
            t: (key: string) => key,
          });
          return () => null;
        },
      }),
    );
    await flushPromises();
    expect(api.loading.value).toBe(false);
    expect(loadError.value).toContain('loadFailed');
  });
});
