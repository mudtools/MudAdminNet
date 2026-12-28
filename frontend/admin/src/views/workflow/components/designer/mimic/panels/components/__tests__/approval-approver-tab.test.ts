import type { ApprovalNodeContext } from '../../../composables/approval-node-context';

import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { APPROVAL_NODE_KEY } from '../../../composables/approval-node-context';
import ApprovalApproverTab from '../approval-approver-tab.vue';

vi.mock('../../../components/PersonRuleMenu.vue', () => ({
  default: defineComponent({
    name: 'PersonRuleMenuStub',
    setup: () => () => h('div'),
  }),
}));

vi.mock('antdv-next', () => {
  const field = (name: string, tag: string) =>
    defineComponent({
      name,
      props: {
        disabled: Boolean,
        options: { type: Array, default: () => [] },
        value: { default: undefined },
      },
      emits: ['change', 'update:value', 'update:modelValue'],
      setup(_, { slots }) {
        return () => h(tag, {}, slots.default?.());
      },
    });
  return {
    Button: field('AntButtonStub', 'span'),
    Input: field('AntInputStub', 'input'),
    RadioGroup: field('AntRadioGroupStub', 'div'),
    Select: field('AntSelectStub', 'div'),
    Tag: field('AntTagStub', 'span'),
  };
});

function makeCtx(overrides: Record<string, unknown> = {}) {
  return {
    addFlag: vi.fn(),
    addRuleFlag: vi.fn(),
    allowSelf: false,
    businessRoute: '',
    changeFormMode: vi.fn(),
    changeTimeoutAction: vi.fn(),
    codeDraft: '',
    codeError: '',
    collaborativeWay: 'or',
    confirmLevel: vi.fn(),
    defaultOnlineBinding: null,
    disabled: false,
    errorCount: 0,
    errors: [],
    ext: {},
    extValidator: { fn: null },
    fieldDescriptors: [],
    fieldPermissions: [],
    flagInput: '',
    flags: [],
    formBindingError: '',
    formMode: 'follow',
    formModeOptions: [],
    handleApprovalType: vi.fn(),
    handleCodeBlur: vi.fn(),
    handleRemove: vi.fn(),
    handleTimeoutBlur: vi.fn(),
    handleUserSelect: vi.fn(),
    isTimeoutApproval: false,
    knownExtList: [],
    levelEnd: 1,
    levelOpen: false,
    levelSource: 'dept',
    levelStart: 1,
    levelUnbounded: false,
    listeners: [],
    name: '审批节点',
    nameError: '',
    nameMap: {},
    nodeEventLabel: '',
    openLevelDialog: vi.fn(),
    openSelect: vi.fn(),
    permissionError: '',
    permissionLabel: (flag: string) => flag,
    remindOptions: [],
    remindValues: [],
    rejectOptions: [],
    rejectTo: undefined,
    removeFlag: vi.fn(),
    rows: [],
    timeoutAction: null,
    timeoutActionDescription: () => '',
    timeoutActionError: '',
    timeoutActionOptions: [],
    timeoutTransferTo: '',
    unknownExtList: [],
    validate: vi.fn(),
    voteError: '',
    voteType: 'ratio',
    voteTypeOptions: [],
    voteValue: '',
    ...overrides,
  } as unknown as ApprovalNodeContext;
}

function mountTab(ctx: ApprovalNodeContext) {
  return mount(ApprovalApproverTab, {
    global: { provide: { [APPROVAL_NODE_KEY]: ctx } },
  });
}

function multiApproveOptions(view: ReturnType<typeof mountTab>) {
  const groups = view.findAllComponents({ name: 'AntRadioGroupStub' });
  const multi = groups[1];
  if (!multi) throw new Error('缺少「多人审批」单选组');
  // 第一个是「发起人自审」，第二个是「多人审批」
  return multi.props('options') as unknown[];
}

describe('approval-approver-tab', () => {
  it('多人审批默认只暴露会签/或签/依次三项', () => {
    const view = mountTab(makeCtx());
    expect(multiApproveOptions(view)).toHaveLength(3);
  });

  it('展开「更多审批方式」后可选票签', async () => {
    const view = mountTab(makeCtx());
    await view.find('button.text-primary').trigger('click');
    expect(multiApproveOptions(view)).toHaveLength(4);
  });

  it('当前值为票签时强制可见，避免选中项消失', () => {
    const view = mountTab(makeCtx({ collaborativeWay: 'vote' }));
    expect(multiApproveOptions(view)).toHaveLength(4);
  });

  it('超时处理默认折叠，开启时调用既有确认入口', async () => {
    const ctx = makeCtx();
    const view = mountTab(ctx);
    expect(view.text()).toContain('开启超时处理');
    const enable = view
      .findAllComponents({ name: 'AntButtonStub' })
      .find((button) => button.text().includes('开启超时处理'));
    if (!enable) throw new Error('缺少「开启超时处理」按钮');
    await enable.trigger('click');
    expect(ctx.handleApprovalType).toHaveBeenCalledWith('timeout');
  });

  it('已开启超时处理时显示关闭入口', () => {
    const view = mountTab(
      makeCtx({ isTimeoutApproval: true, ext: { timeout: 'PT12H' } }),
    );
    expect(view.text()).toContain('关闭超时处理');
    expect(view.text()).not.toContain('开启超时处理');
  });
});
