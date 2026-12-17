import type { HandlerAuthVo } from '@/api/workflow/designer/model';
import type { FlowIssue } from '@mud/workflow/core';

import { computed, ref } from 'vue';

import { createApprovalStep } from '@mud/workflow/core';
import { afterEach, describe, expect, it, vi } from 'vitest';

import { useFlowDocument } from '../use-flow-document';
import { useFlowOverlays } from '../use-flow-overlays';
import { useFlowSelection } from '../use-flow-selection';

const modal = vi.hoisted(() => ({
  confirms: [] as Array<Record<string, unknown>>,
}));

vi.mock('antdv-next', () => ({
  Modal: {
    confirm: (options: Record<string, unknown>) => {
      modal.confirms.push(options);
    },
  },
}));

function confirmAt(index: number): Record<string, unknown> {
  const item = modal.confirms[index];
  if (!item) throw new Error(`缺少确认框 ${index}`);
  return item;
}

function issue(partial: Partial<FlowIssue>): FlowIssue {
  return {
    level: 'error',
    message: partial.message ?? '问题',
    ...partial,
  } as FlowIssue;
}

interface SetupOptions {
  errorIssues?: FlowIssue[];
  warningIssues?: FlowIssue[];
}

function setup(options: SetupOptions = {}) {
  const flow = useFlowDocument();
  const selectionApi = useFlowSelection();
  const notify = vi.fn();
  const t = (key: string, args?: Record<string, unknown>) =>
    args ? `${key}:${JSON.stringify(args)}` : key;
  const handlerPickerApi = { open: vi.fn(), setData: vi.fn() };
  const deps = {
    activeTab: ref<'basic' | 'flow' | 'form' | 'release'>('basic'),
    commit: flow.commit,
    currentId: computed(() => 'def-1'),
    descriptorGuideOpen: ref(false),
    dirty: flow.dirty,
    disabled: computed(() => false),
    document: flow.document,
    errorIssues: computed(() => options.errorIssues ?? []),
    handlerPickerApi,
    isDesktop: ref(true),
    loading: ref(false),
    nameMap: ref({}),
    notify,
    panelOpen: ref(false),
    previewDocument: ref(null),
    previewOpen: ref(false),
    previewStepId: ref(null),
    previewStatusText: ref(''),
    problemOpen: ref(false),
    refreshNameMap: vi.fn(async () => {}),
    save: vi.fn(async () => true),
    select: selectionApi.select,
    selection: selectionApi.selection,
    structure: {
      updateApproval: (id: string, patch: Record<string, unknown>) => {
        const step = flow.document.value.steps.find((item) => item.id === id);
        if (step) Object.assign(step, patch);
      },
    },
    t,
    warningIssues: computed(() => options.warningIssues ?? []),
  };
  const overlays = useFlowOverlays(deps);
  return {
    deps,
    flow,
    handlerPickerApi,
    notify,
    overlays,
    selection: selectionApi.selection,
  };
}

afterEach(() => {
  modal.confirms.length = 0;
});

describe('流程浮层与定位', () => {
  it('预览前重置快照并刷新名称映射', async () => {
    const { deps, overlays } = setup();
    deps.previewOpen.value = true;
    await overlays.openPreview();
    expect(deps.refreshNameMap).toHaveBeenCalledTimes(1);
    expect(deps.previewDocument.value).toBeNull();
    expect(deps.previewStepId.value).toBeNull();
    expect(deps.previewStatusText.value).toBe('');
    expect(deps.previewOpen.value).toBe(true);
  });

  it('模拟：干净定义直接打开；脏定义先保存再打开', async () => {
    const { overlays } = setup();
    await overlays.handleSimulate();
    expect(overlays.simulateOpen.value).toBe(true);

    const dirtySetup = setup();
    dirtySetup.flow.commit((draft) => {
      draft.flowName = '脏';
    });
    await dirtySetup.overlays.handleSimulate();
    expect(modal.confirms).toHaveLength(1);
    expect(dirtySetup.overlays.simulateOpen.value).toBe(false);
    await (confirmAt(0).onOk as () => Promise<void>)();
    expect(dirtySetup.deps.save).toHaveBeenCalledTimes(1);
    expect(dirtySetup.overlays.simulateOpen.value).toBe(true);
  });

  it('切换在线表单清空残留描述符并进入可撤销历史', () => {
    const { deps, flow, overlays } = setup();
    deps.document.value.formBinding = { kind: 'BUSINESS', route: 'leave' };
    deps.document.value.startExt = {
      BusinessFormDescriptor: JSON.stringify({ fields: [] }),
    };

    overlays.switchToOnlineForm();
    expect(flow.document.value.formBinding).toEqual({
      formId: '',
      formVersionId: '',
      kind: 'ONLINE',
    });
    expect(flow.document.value.formDesign).toBeUndefined();
    expect(
      flow.document.value.startExt?.BusinessFormDescriptor,
    ).toBeUndefined();
    expect(deps.descriptorGuideOpen.value).toBe(false);
    expect(flow.canUndo.value).toBe(true);
  });

  it('改为无表单需二次确认后生效', async () => {
    const { deps, flow, overlays } = setup();
    deps.document.value.formBinding = { kind: 'BUSINESS', route: 'leave' };
    overlays.confirmSwitchToNoForm();
    expect(modal.confirms).toHaveLength(1);
    expect(flow.document.value.formBinding).not.toBeNull();
    (confirmAt(0).onOk as () => void)();
    expect(flow.document.value.formBinding).toBeNull();
    expect(deps.descriptorGuideOpen.value).toBe(false);
  });

  it('问题定位按锚点切页签或选中节点，移动端补充打开面板', () => {
    const { deps, overlays, selection } = setup();
    deps.isDesktop.value = true;
    overlays.handleLocate(issue({ anchor: 'basic' }));
    expect(deps.activeTab.value).toBe('basic');
    expect(deps.problemOpen.value).toBe(false);

    const step = createApprovalStep('审批');
    deps.document.value.steps.push(step);
    overlays.handleLocate(issue({ stepId: step.id }));
    expect(selection.value).toEqual({ id: step.id, type: 'step' });

    deps.isDesktop.value = false;
    deps.panelOpen.value = false;
    overlays.handleLocate(issue({ stepId: step.id }));
    expect(deps.panelOpen.value).toBe(true);
  });

  it('办理人选择器回填权限标识并去重', () => {
    const { deps, handlerPickerApi, overlays } = setup();
    const step = createApprovalStep('审批');
    step.permissionFlag = ['a', 'b'];
    deps.document.value.steps.push(step);
    deps.nameMap.value = { a: '张三' };

    overlays.openHandlerPicker(step.id, 'handler');
    expect(handlerPickerApi.setData).toHaveBeenCalledWith({
      selected: [
        { handlerName: '张三', storageId: 'a' },
        { handlerName: 'b', storageId: 'b' },
      ],
      tab: 'handler',
    });
    expect(handlerPickerApi.open).toHaveBeenCalled();

    const rows: HandlerAuthVo[] = [
      { handlerName: '李四', storageId: 'c' },
      { handlerName: '张三', storageId: 'a' },
    ] as HandlerAuthVo[];
    overlays.handlePickerFinish(rows);
    expect(step.permissionFlag).toEqual(['c', 'a']);
    expect(deps.refreshNameMap).toHaveBeenCalled();
  });

  it('面板完成态按端区分：桌面提示自动保存，移动端关闭面板', () => {
    const { deps, notify, overlays } = setup();
    overlays.handlePanelDone();
    expect(notify).toHaveBeenCalledWith(
      'pages.workflow.mimic.designer.autoSaved',
    );

    deps.isDesktop.value = false;
    deps.panelOpen.value = true;
    overlays.handlePanelDone();
    expect(deps.panelOpen.value).toBe(false);
  });

  it('重新校验回报错误/警告数量', () => {
    const { notify, overlays } = setup({
      errorIssues: [issue({ message: 'e' })],
      warningIssues: [
        issue({ level: 'warning', message: 'w1' }),
        issue({ level: 'warning', message: 'w2' }),
      ],
    });
    overlays.problemsRevalidate();
    expect(notify).toHaveBeenCalledWith(
      'pages.workflow.mimic.designer.revalidated:{"errors":1,"warnings":2}',
    );
  });
});
