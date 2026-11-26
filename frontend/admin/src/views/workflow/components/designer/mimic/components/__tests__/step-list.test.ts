import type { FlowDocument, FlowStep, Selection } from '@mud/workflow/core';

import { mount } from '@vue/test-utils';
import { computed, nextTick, ref } from 'vue';

import { createEmptyDocument } from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import { FLOW_EDITOR_KEY } from '../../composables/use-flow-editor';
import InsertLine from '../InsertLine.vue';
import StepList from '../StepList.vue';

function createContext(steps: FlowStep[]) {
  const document = ref<FlowDocument>({
    ...createEmptyDocument(),
    flowName: '请假审批',
    flowCode: 'leave',
    steps,
  });
  const selection = ref<Selection>({ type: 'flow' });
  const context = {
    addBranch: vi.fn(),
    commit: vi.fn(),
    disabled: false,
    document,
    duplicate: vi.fn(),
    errors: computed(() => new Map<string, string[]>()),
    issues: computed(() => []),
    insert: vi.fn(),
    move: vi.fn(),
    moveBranch: vi.fn(),
    nameMap: ref({ 'role:1': '部门负责人' }),
    notify: vi.fn(),
    remove: vi.fn(),
    removeCondition: vi.fn(),
    rename: vi.fn(),
    renameCode: vi.fn(),
    select: vi.fn((next: Selection) => {
      selection.value = next;
    }),
    selection,
    updateApplicant: vi.fn(),
    updateApproval: vi.fn(),
    updateBranch: vi.fn(),
  };
  return context;
}

const approvalStep: FlowStep = {
  kind: 'approval',
  id: 'a',
  name: '经理审批',
  permissionFlag: ['role:1'],
  collaborativeWay: 'or',
  formCustom: 'N',
};

const branchStep: FlowStep = {
  kind: 'branch',
  id: 'gw',
  gateway: 'serial',
  branches: [
    {
      id: 'b1',
      name: '大额',
      condition: 'gt@@amount|1000',
      steps: [
        {
          kind: 'approval',
          id: 'b',
          name: '财务审批',
          permissionFlag: ['role:2'],
          collaborativeWay: 'or',
          formCustom: 'N',
        },
      ],
    },
    {
      id: 'b2',
      name: '其他情况',
      condition: '',
      steps: [],
    },
  ],
};

describe('StepList', () => {
  it('渲染审批节点摘要与分支条件', () => {
    const context = createContext([approvalStep, branchStep]);
    const wrapper = mount(StepList, {
      props: { parentId: 'root', steps: [approvalStep, branchStep] },
      global: { provide: { [FLOW_EDITOR_KEY]: context } },
    });

    expect(wrapper.text()).toContain('经理审批');
    expect(wrapper.text()).toContain('部门负责人');
    expect(wrapper.text()).toContain('条件分支');
    expect(wrapper.text()).toContain('amount > 1000');
    expect(wrapper.text()).toContain('财务审批');
    wrapper.unmount();
  });

  it('点击节点写入选中状态', async () => {
    const context = createContext([approvalStep]);
    const wrapper = mount(StepList, {
      props: { parentId: 'root', steps: [approvalStep] },
      global: { provide: { [FLOW_EDITOR_KEY]: context } },
    });

    await wrapper.find('[data-step-id="a"]').trigger('click');
    expect(context.select).toHaveBeenCalledWith({ type: 'step', id: 'a' });
    wrapper.unmount();
  });

  it('空序列渲染插入入口', () => {
    const context = createContext([]);
    const wrapper = mount(StepList, {
      props: { parentId: 'root', steps: [] },
      global: { provide: { [FLOW_EDITOR_KEY]: context } },
    });
    expect(wrapper.find('[aria-label="在流程开头插入节点"]').exists()).toBe(
      true,
    );
    wrapper.unmount();
  });

  it('宽屏顶层分支渲染横向泳道', () => {
    vi.stubGlobal(
      'matchMedia',
      vi.fn().mockImplementation((query: string) => ({
        matches: true,
        media: query,
        onchange: null,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
        addListener: vi.fn(),
        removeListener: vi.fn(),
        dispatchEvent: vi.fn(),
      })),
    );
    const context = createContext([branchStep]);
    const wrapper = mount(StepList, {
      props: { depth: 0, parentId: 'root', steps: [branchStep] },
      global: { provide: { [FLOW_EDITOR_KEY]: context } },
    });

    expect(wrapper.find('[data-lane-layout="true"]').exists()).toBe(true);
    expect(wrapper.findAll('.branch-lane').length).toBe(2);
    expect(wrapper.text()).toContain('从左到右匹配，第一个命中生效');
    expect(wrapper.find('[aria-label="前移分支"]').exists()).toBe(true);

    wrapper.unmount();
    vi.unstubAllGlobals();
  });

  it('嵌套分支保持纵向布局', () => {
    vi.stubGlobal(
      'matchMedia',
      vi.fn().mockImplementation((query: string) => ({
        matches: true,
        media: query,
        onchange: null,
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
        addListener: vi.fn(),
        removeListener: vi.fn(),
        dispatchEvent: vi.fn(),
      })),
    );
    const context = createContext([branchStep]);
    const wrapper = mount(StepList, {
      props: { depth: 1, parentId: 'root', steps: [branchStep] },
      global: { provide: { [FLOW_EDITOR_KEY]: context } },
    });

    expect(wrapper.find('[data-lane-layout="true"]').exists()).toBe(false);
    expect(wrapper.text()).toContain('自上而下匹配，第一个命中生效');

    wrapper.unmount();
    vi.unstubAllGlobals();
  });
});

describe('InsertLine', () => {
  it('选择审批人后调用插入', async () => {
    const context = createContext([]);
    const wrapper = mount(InsertLine, {
      attachTo: document.body,
      props: { index: 0, parentId: 'root' },
      global: { provide: { [FLOW_EDITOR_KEY]: context } },
    });

    await wrapper.find('[aria-label="在流程开头插入节点"]').trigger('click');
    await nextTick();
    await new Promise((resolve) => setTimeout(resolve, 100));

    const option = [...document.body.querySelectorAll('button')].find(
      (button) => button.textContent?.includes('审批人'),
    );
    option?.click();
    await nextTick();

    expect(context.insert).toHaveBeenCalledWith('root', 0, 'approval');
    wrapper.unmount();
    document.body.innerHTML = '';
  });
});
