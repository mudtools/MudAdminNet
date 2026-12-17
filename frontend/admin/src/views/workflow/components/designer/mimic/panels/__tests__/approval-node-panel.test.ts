import type { FlowDocument, FlowIssue, Selection } from '@mud/workflow/core';

import type { FlowEditorContext } from '../../composables/use-flow-editor';

import { mount } from '@vue/test-utils';
import { computed, defineComponent, nextTick, ref } from 'vue';

import {
  FIELD_PERMISSION_EXT_CODE,
  parseFieldPermissions,
} from '@mud/workflow/core';
import { Modal } from 'antdv-next';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useApprovalNode } from '../../composables/use-approval-node';
import { FLOW_EDITOR_KEY } from '../../composables/use-flow-editor';
import ApprovalNodePanel from '../ApprovalNodePanel.vue';

const flushPromises = () =>
  new Promise((resolve) => {
    setTimeout(resolve, 0);
  });

function mountApi(editor: FlowEditorContext): {
  api: ReturnType<typeof useApprovalNode>;
  unmount: () => void;
} {
  const wrapper = mount(
    defineComponent({
      name: 'ApprovalNodeHost',
      setup: () => ({ api: useApprovalNode(editor) }),
      template: '<div />',
    }),
  );
  return {
    api: wrapper.vm.api as ReturnType<typeof useApprovalNode>,
    unmount: () => wrapper.unmount(),
  };
}

vi.mock('@/components', () => ({
  useVbenModal: () => [
    defineComponent({ name: 'HandlerSelectModalStub', template: '<div />' }),
    { open: vi.fn(), setData: vi.fn() },
  ],
}));

vi.mock('@/api/workflow/designer', () => ({
  handlerFeedback: vi.fn(async () => []),
  listenerList: vi.fn(async () => []),
  nodeExt: vi.fn(async () => []),
}));

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string, params?: Record<string, unknown>) =>
      params ? `${key}:${JSON.stringify(params)}` : key,
  }),
}));

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  return {
    ...actual,
    Modal: { ...actual.Modal, confirm: vi.fn() },
  };
});

function createDocument(): FlowDocument {
  return {
    applicant: { id: 'applicant', name: '发起人' },
    canEdit: true,
    definitionStatus: 'draft',
    designRevision: '0',
    endCode: 'end',
    flowCode: '',
    flowName: '请假',
    formBinding: null,
    id: null,
    modelValue: 'MIMIC',
    startCode: 'start',
    steps: [
      {
        code: 'a1',
        collaborativeWay: 'or',
        id: 'a1',
        kind: 'approval',
        name: '主管审批',
        nodeKind: 'approval',
        permissionFlag: [],
      },
    ],
  } as unknown as FlowDocument;
}

function createEditor(document: FlowDocument) {
  const issues = computed(() => [] as FlowIssue[]);
  const selection = ref<Selection>({ id: 'a1', type: 'step' });
  const nameMap = ref<Record<string, string>>({});
  const remove = vi.fn();
  const renameCode = vi.fn();
  const commits: ((draft: FlowDocument) => void)[] = [];
  const editor: FlowEditorContext = {
    addBranch: vi.fn(),
    addDefaultBranch: vi.fn(),
    closePanel: vi.fn(),
    commit: (mutator: (draft: FlowDocument) => void) => {
      commits.push(mutator);
      mutator(document);
    },
    disabled: false,
    document: ref(document),
    duplicate: vi.fn(),
    errors: computed(() => new Map()),
    fieldDescriptors: ref(undefined),
    insert: vi.fn(),
    issues,
    move: vi.fn(),
    moveBranch: vi.fn(),
    nameMap,
    openHandlerPicker: undefined,
    openPanel: vi.fn(),
    remove,
    removeCondition: vi.fn(),
    rename: vi.fn(),
    renameCode,
    select: vi.fn(),
    selection,
    updateApplicant: vi.fn(),
    updateApproval: vi.fn(),
    updateBranch: vi.fn(),
  } as unknown as FlowEditorContext;
  return { commits, editor, nameMap };
}

function stepOf(document: FlowDocument) {
  return document.steps.find((item) => item.id === 'a1') as unknown as {
    collaborativeWay: string;
    ext?: Record<string, unknown>;
    formBinding?: null | { kind: string; route?: string };
    listenerPath?: string;
    listenerType?: string;
    name: string;
    permissionFlag: string[];
    rejectTo?: string;
    vote?: { type: string; value: string };
  };
}

describe('审批节点面板状态', () => {
  let api: ReturnType<typeof useApprovalNode>;
  let document: FlowDocument;
  let host: null | {
    api: ReturnType<typeof useApprovalNode>;
    unmount: () => void;
  } = null;

  beforeEach(() => {
    document = createDocument();
    host = mountApi(createEditor(document).editor);
    api = host.api;
  });

  afterEach(() => {
    host?.unmount();
    host = null;
  });

  it('提交节点名称与表单绑定模式', () => {
    api.name.value = '经理审批';
    expect(stepOf(document).name).toBe('经理审批');

    api.changeFormMode('none');
    expect(stepOf(document).formBinding).toBeNull();

    api.changeFormMode('business');
    expect(stepOf(document).formBinding).toEqual({
      kind: 'BUSINESS',
      route: '',
    });
    api.businessRoute.value = ' leave / main ';
    expect(stepOf(document).formBinding).toEqual({
      kind: 'BUSINESS',
      route: 'leave / main',
    });
  });

  it('会签方式切到票决时初始化比例规则，切换票决类型重置阈值', () => {
    api.collaborativeWay.value = 'vote';
    expect(stepOf(document).vote).toEqual({ type: 'ratio', value: '50' });

    api.voteType.value = 'passCount';
    expect(stepOf(document).vote).toEqual({ type: 'passCount', value: '1' });

    api.rejectTo.value = 'applicant';
    expect(stepOf(document).rejectTo).toBe('applicant');
    api.rejectTo.value = undefined;
    expect(stepOf(document).rejectTo).toBeUndefined();
  });

  it('办理人标记去重、删除与逐级审批追加', () => {
    api.addRuleFlag('role:manager');
    api.addRuleFlag('role:manager');
    expect(stepOf(document).permissionFlag).toEqual(['role:manager']);

    api.levelSource.value = 'dept';
    api.levelStart.value = 2;
    api.levelEnd.value = 5;
    api.confirmLevel();
    expect(stepOf(document).permissionFlag).toEqual([
      'role:manager',
      'level:dept:2..5',
    ]);

    api.removeFlag(0);
    expect(stepOf(document).permissionFlag).toEqual(['level:dept:2..5']);
  });

  it('自审开关写入扩展属性并随扩展保存透传', async () => {
    api.allowSelf.value = true;
    expect(api.ext.value.AllowSelfApprove).toBe('true');

    await api.syncStep(true);
    api.ext.value.custom = 'x';
    await nextTick();
    expect(stepOf(document).ext?.custom).toBe('x');
  });

  it('开启超时需二次确认，转入目标缺省校验不通过', async () => {
    await api.syncStep(true);
    api.handleApprovalType('timeout');
    const confirm = vi.mocked(Modal.confirm).mock.calls.at(-1)?.[0] as {
      onOk: () => void;
    };
    confirm.onOk();
    expect(api.ext.value.timeout).toBe('PT12H');
    expect(api.ext.value.timeoutAction).toBe('autoPass');

    api.changeTimeoutAction('transferTo');
    expect(api.ext.value.timeoutAction).toBe('transferTo:');
    expect(api.timeoutActionError.value).toContain('timeoutTransferUnset');
    await expect(api.validate()).resolves.toBe(false);

    api.timeoutTransferTo.value = 'a2';
    expect(api.ext.value.timeoutAction).toBe('transferTo:a2');
    await expect(api.validate()).resolves.toBe(true);
  });

  it('办理人选择结果整体覆盖权限标记', () => {
    api.handleUserSelect([
      { handlerName: '张三', storageId: 'u1' },
      { handlerName: '李四', storageId: 'u2' },
      { handlerName: '重复', storageId: 'u1' },
    ] as never);
    expect(stepOf(document).permissionFlag).toEqual(['u1', 'u2']);
  });

  it('监听器与字段权限变更回写节点', async () => {
    await api.syncStep(true);
    api.rows.value = [{ listenerPath: 'l1', listenerType: 'class' }];
    await nextTick();
    expect(stepOf(document).listenerType).toBe('class');
    expect(stepOf(document).listenerPath).toBe('l1');

    api.fieldPermissions.value = [{ field: 'amount', mode: 'readonly' }];
    await nextTick();
    const ext = stepOf(document).ext as Record<string, string>;
    expect(
      parseFieldPermissions(ext[FIELD_PERMISSION_EXT_CODE]).map(
        (row) => row.field,
      ),
    ).toContain('amount');
  });

  it('同步节点时拉取已选办理人名称与超时配置', async () => {
    const { editor, nameMap } = createEditor(document);
    stepOf(document).permissionFlag = ['u1'];
    const feedback = await import('@/api/workflow/designer');
    vi.mocked(feedback.handlerFeedback).mockResolvedValueOnce([
      { handlerName: '张三', storageId: 'u1' },
    ]);
    stepOf(document).ext = { timeout: 'PT6H' };
    const next = mountApi(editor);
    api = next.api;
    await api.syncStep(true);

    expect(nameMap.value.u1).toBe('张三');
    expect(api.ext.value.timeout).toBe('PT6H');
    expect(api.codeDraft.value).toBe('a1');
  });
});

describe('审批节点面板壳', () => {
  const stubs = {
    ApprovalAdvancedTab: true,
    ApprovalApproverTab: true,
    ApprovalPermissionTab: true,
    Button: defineComponent({
      name: 'AntButtonStub',
      template: '<button class="stub-btn"><slot /></button>',
    }),
    Checkbox: true,
    Input: defineComponent({ name: 'AntInputStub', template: '<input />' }),
    InputNumber: true,
    Modal: defineComponent({
      name: 'AntModalStub',
      template: '<div><slot /></div>',
    }),
    RadioGroup: true,
    TabPane: true,
    Tabs: defineComponent({
      name: 'AntTabsStub',
      template: '<div><slot /></div>',
    }),
    Tag: true,
  };

  function findButton(wrapper: ReturnType<typeof mount>, text: string) {
    const button = wrapper
      .findAll('button')
      .find((item) => item.text().includes(text));
    if (!button) throw new Error(`缺少按钮：${text}`);
    return button;
  }

  it('渲染名称与页签，完成/删除按钮行为正确', async () => {
    const document = createDocument();
    const { editor } = createEditor(document);
    const wrapper = mount(ApprovalNodePanel, {
      global: {
        mocks: { $t: (key: string) => key },
        provide: { [FLOW_EDITOR_KEY]: editor },
        stubs,
      },
    });
    await flushPromises();

    expect(wrapper.find('input').exists()).toBe(true);
    await findButton(wrapper, 'approvalPanel.done').trigger('click');
    expect(wrapper.emitted('done')).toBeTruthy();

    await findButton(wrapper, 'approvalPanel.deleteNode').trigger('click');
    expect(vi.mocked(Modal.confirm)).toHaveBeenCalled();
    wrapper.unmount();
  });
});
