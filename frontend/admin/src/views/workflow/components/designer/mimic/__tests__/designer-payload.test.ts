import type { DefJson } from '@mud/contracts/workflow';

import { config, flushPromises, mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import {
  handlerFeedback,
  queryDefById,
  saveDesignerJson,
} from '@/api/workflow/designer';
import { flowFormFields, flowFormVersions } from '@/api/workflow/form';
import {
  createEmptyDocument,
  serializeConditionAst,
  serializeDocument,
} from '@mud/workflow/core';
import { Select } from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import MimicDesigner from '../MimicDesigner.vue';

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: vi.fn() }),
}));

vi.mock('@/api/workflow/designer', () => ({
  handlerFeedback: vi.fn(),
  queryDefById: vi.fn(),
  saveDesignerJson: vi.fn(),
  validateDesignerDefinition: vi.fn(),
}));

vi.mock('@/api/workflow/definition', () => ({
  getHisListByKey: vi.fn(),
  workflowDefinitionCopy: vi.fn(),
  workflowDefinitionPublish: vi.fn(),
}));

vi.mock('@/api/workflow/form', () => ({
  flowFormCategoryTree: vi.fn(),
  flowFormFields: vi.fn(),
  flowFormVersion: vi.fn(),
  flowFormVersions: vi.fn(),
}));

vi.mock('@/components', () => ({
  useVbenModal: () => [
    {
      name: 'HandlerPickerStub',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          (slots as any).default?.(),
    },
    { setData: vi.fn(), open: vi.fn() },
  ],
}));

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

function makeDef(): DefJson {
  const document = createEmptyDocument();
  document.id = '57400566265417728';
  document.flowCode = 'demo_leave';
  document.flowName = '请假申请';
  document.designRevision = '3';
  const def = serializeDocument(document);
  return { ...def, categoryList: [], formPathList: [] } as DefJson;
}

function mountDesigner() {
  const errors: unknown[] = [];
  config.global.config.errorHandler = (err) => {
    errors.push(err);
  };
  const wrapper = mount(MimicDesigner, {
    props: { definitionId: '57400566265417728' },
    global: { stubs: { WorkflowFormDesigner: true } },
  });
  return { errors, wrapper };
}

async function openTab(
  wrapper: ReturnType<typeof mountDesigner>['wrapper'],
  label: string,
) {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text() === label);
  if (!button) throw new Error(`未找到页签：${label}`);
  await button.trigger('click');
  await flushPromises();
}

/** 表单页签按需挂载（WP7）：先打开页签再取共享编辑器。 */
async function editorOf(wrapper: ReturnType<typeof mountDesigner>['wrapper']) {
  await openTab(wrapper, '表单设计');
  const formTab: any = wrapper.findComponent({ name: 'FormDesignTab' }).vm;
  return formTab.$.setupState.editor as {
    commit: (mutate: (draft: any) => void) => void;
    document: { value: { formBinding: unknown } };
  };
}

describe('MimicDesigner 渲染期载荷容错（P0-1/P0-2 回归）', () => {
  beforeEach(() => {
    vi.mocked(queryDefById).mockResolvedValue(makeDef() as never);
    vi.mocked(handlerFeedback).mockResolvedValue([]);
    vi.mocked(flowFormFields).mockResolvedValue([]);
    vi.mocked(saveDesignerJson).mockResolvedValue({
      definitionId: '57400566265417728',
      revision: 4,
    } as never);
  });

  it('不完整 ONLINE 绑定不再中断渲染，表单设计页签内容跟随', async () => {
    const { errors, wrapper } = mountDesigner();
    await flushPromises();
    const editor = await editorOf(wrapper);
    expect(wrapper.text()).toContain('当前为无表单流程');
    editor.commit((draft: any) => {
      draft.formBinding = { kind: 'ONLINE', formId: '', formVersionId: '' };
    });
    await nextTick();
    await flushPromises();

    // 渲染期零异常；页签内容跟随到「新增在线表单」分支
    expect(errors).toHaveLength(0);
    expect(wrapper.findComponent({ name: 'FormDesignTab' }).exists()).toBe(
      true,
    );
    expect(wrapper.text()).not.toContain('当前为无表单流程');
    expect(wrapper.text()).toContain('表单编码');

    editor.commit((draft: any) => {
      draft.formBinding = {
        kind: 'ONLINE',
        formId: '900802',
        formVersionId: '',
      };
    });
    await nextTick();
    await flushPromises();
    expect(errors).toHaveLength(0);

    wrapper.unmount();
  });

  it('基础设置保持打开时选择表单会立即加载版本并自动选中', async () => {
    vi.mocked(flowFormVersions).mockResolvedValue([
      { id: '900812', version: 'v1', isPublish: 1 },
    ] as never);
    const { errors, wrapper } = mountDesigner();
    await flushPromises();

    const editor = await editorOf(wrapper);
    await openTab(wrapper, '基础设置');
    expect(
      wrapper.findComponent({ name: 'FlowPropertiesPanel' }).exists(),
    ).toBe(true);
    editor.commit((draft: any) => {
      draft.formBinding = { kind: 'ONLINE', formId: '', formVersionId: '' };
    });
    await nextTick();
    await flushPromises();
    // 切换到在线表单不应让面板随渲染中断卸载
    expect(errors).toHaveLength(0);
    expect(
      wrapper.findComponent({ name: 'FlowPropertiesPanel' }).exists(),
    ).toBe(true);

    // 只写 formId（版本尚未带出）——修复前此处形成死锁
    editor.commit((draft: any) => {
      draft.formBinding = {
        kind: 'ONLINE',
        formId: '900802',
        formVersionId: '',
      };
    });
    await nextTick();
    await flushPromises();

    expect(errors).toHaveLength(0);
    expect(vi.mocked(flowFormVersions)).toHaveBeenCalledTimes(1);
    expect(vi.mocked(flowFormVersions)).toHaveBeenCalledWith('900802');
    expect(editor.document.value.formBinding).toEqual({
      kind: 'ONLINE',
      formId: '900802',
      formVersionId: '900812',
    });
    expect(
      wrapper.findComponent({ name: 'FlowPropertiesPanel' }).exists(),
    ).toBe(true);

    wrapper.unmount();
  });

  it('存在可用版本时优先带出工作草稿而非已发布版本', async () => {
    vi.mocked(flowFormVersions).mockResolvedValue([
      { id: '900812', version: 'v1', isPublish: 1 },
      { id: '900813', version: 'v2', isPublish: 0 },
    ] as never);
    const { errors, wrapper } = mountDesigner();
    await flushPromises();
    const editor = await editorOf(wrapper);
    await openTab(wrapper, '基础设置');
    editor.commit((draft: any) => {
      draft.formBinding = {
        kind: 'ONLINE',
        formId: '900802',
        formVersionId: '',
      };
    });
    await nextTick();
    await flushPromises();

    expect(errors).toHaveLength(0);
    expect(editor.document.value.formBinding).toEqual({
      kind: 'ONLINE',
      formId: '900802',
      formVersionId: '900813',
    });

    wrapper.unmount();
  });

  it('全部版本已失效时不自动带出版本', async () => {
    vi.mocked(flowFormVersions).mockResolvedValue([
      { id: '900814', version: 'v3', isPublish: 9 },
    ] as never);
    const { errors, wrapper } = mountDesigner();
    await flushPromises();
    const editor = await editorOf(wrapper);
    await openTab(wrapper, '基础设置');
    editor.commit((draft: any) => {
      draft.formBinding = {
        kind: 'ONLINE',
        formId: '900802',
        formVersionId: '',
      };
    });
    await nextTick();
    await flushPromises();

    expect(errors).toHaveLength(0);
    expect(editor.document.value.formBinding).toEqual({
      kind: 'ONLINE',
      formId: '900802',
      formVersionId: '',
    });

    wrapper.unmount();
  });
});

describe('FlowPropertiesPanel 表单版本下拉与对账（WP6/WP7）', () => {
  beforeEach(() => {
    vi.mocked(queryDefById).mockResolvedValue(makeDef() as never);
    vi.mocked(handlerFeedback).mockResolvedValue([]);
  });

  it('表单版本选项携带状态键并禁用已失效版本', async () => {
    vi.mocked(flowFormVersions).mockResolvedValue([
      { id: '900812', version: 'v1', isPublish: 1 },
      { id: '900813', version: 'v2', isPublish: 9 },
      { id: '900815', version: 'v3', isPublish: 0 },
    ] as never);
    const { errors, wrapper } = mountDesigner();
    await flushPromises();
    const editor = await editorOf(wrapper);
    await openTab(wrapper, '基础设置');

    editor.commit((draft: any) => {
      draft.formBinding = {
        kind: 'ONLINE',
        formId: '900802',
        formVersionId: '',
      };
    });
    await nextTick();
    await flushPromises();

    expect(errors).toHaveLength(0);
    const versionSelect = wrapper
      .findAllComponents(Select)
      .find((item) =>
        (item.props('options') as { value?: string }[]).some(
          (option) => option.value === '900812',
        ),
      );
    if (!versionSelect) throw new Error('未找到表单版本下拉');
    expect(
      (
        versionSelect.props('options') as {
          disabled: boolean;
          statusKey: string;
          value: string;
        }[]
      ).map((option) => [option.value, option.statusKey, option.disabled]),
    ).toEqual([
      ['900812', 'published', false],
      ['900813', 'invalid', true],
      ['900815', 'workingDraft', false],
    ]);

    wrapper.unmount();
  });

  it('业务描述符与共享清单对账：一致通过，漂移列出明细', async () => {
    const { errors, wrapper } = mountDesigner();
    await flushPromises();
    const editor = await editorOf(wrapper);
    await openTab(wrapper, '基础设置');

    const descriptor = (
      fields: { controlType: string; field: string; valueType?: string }[],
    ): Record<string, unknown> => ({
      engine: 'business-descriptor',
      fields,
      schemaVersion: 1,
    });
    editor.commit((draft: any) => {
      draft.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
      draft.startExt = {
        BusinessFormDescriptor: descriptor([
          { controlType: 'select', field: 'leaveType' },
          { controlType: 'datePicker', field: 'startDate', valueType: 'date' },
          { controlType: 'datePicker', field: 'endDate', valueType: 'date' },
          {
            controlType: 'inputNumber',
            field: 'leaveDays',
            valueType: 'number',
          },
          { controlType: 'textarea', field: 'remark' },
        ]),
      };
    });
    await nextTick();
    await flushPromises();

    const panel = wrapper.findComponent({ name: 'FlowPropertiesPanel' });
    expect(panel.text()).toContain('字段对账一致');
    expect(errors).toHaveLength(0);

    // leaveType 控件漂移、缺 remark、多 extra
    editor.commit((draft: any) => {
      draft.startExt = {
        BusinessFormDescriptor: descriptor([
          { controlType: 'input', field: 'leaveType' },
          { controlType: 'datePicker', field: 'startDate', valueType: 'date' },
          { controlType: 'datePicker', field: 'endDate', valueType: 'date' },
          {
            controlType: 'inputNumber',
            field: 'leaveDays',
            valueType: 'number',
          },
          { controlType: 'input', field: 'extra' },
        ]),
      };
    });
    await nextTick();
    await flushPromises();

    const text = panel.text();
    expect(text).toContain('发现 3 处字段漂移');
    expect(text).toContain('leaveType');
    expect(text).toContain('extra');
    expect(text).toContain('remark');

    wrapper.unmount();
  });
});

describe('失效引用修复向导接线（WP5）', () => {
  function makeRefDef(): DefJson {
    const document = createEmptyDocument();
    document.id = '57400566265417728';
    document.flowCode = 'demo_leave';
    document.flowName = '请假申请';
    document.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    document.startExt = {
      BusinessFormDescriptor: {
        engine: 'business-descriptor',
        fields: [],
        route: '/workflow/leave',
        schemaVersion: 1,
      },
    };
    document.steps = [
      {
        branches: [
          {
            assignments: [],
            condition: serializeConditionAst({
              children: [
                {
                  field: 'formData.amount',
                  op: 'compare',
                  operator: 'gt',
                  value: 10,
                },
              ],
              op: 'all',
            }),
            id: 'rule-1',
            name: '大额',
            steps: [],
          },
          { condition: '', id: 'else', name: '其他情况', steps: [] },
        ],
        gateway: 'serial',
        id: 'decision',
        kind: 'branch',
        name: '规则集',
      } as never,
    ];
    return {
      ...serializeDocument(document),
      categoryList: [],
      formPathList: [],
    } as DefJson;
  }

  it('问题抽屉的「修复失效引用」打开失效引用向导', async () => {
    vi.mocked(queryDefById).mockResolvedValue(makeRefDef() as never);
    vi.mocked(handlerFeedback).mockResolvedValue([]);
    const { errors, wrapper } = mountDesigner();
    await flushPromises();

    const issueButton = wrapper
      .findAll('button')
      .find((item) => item.text().includes('个问题'));
    if (!issueButton) throw new Error('未找到问题入口');
    await issueButton.trigger('click');
    await flushPromises();

    const problemDrawer = wrapper.findComponent({ name: 'ProblemDrawer' });
    expect(problemDrawer.exists()).toBe(true);
    expect(problemDrawer.props('open')).toBe(true);
    expect(problemDrawer.props('staleCount')).toBeGreaterThan(0);

    // antd Drawer 内容挂在 body，需在全局 DOM 中查找
    const fixButton = Array.from(document.querySelectorAll('button')).find(
      (item) => item.textContent?.includes('修复失效引用'),
    );
    if (!fixButton) throw new Error('未找到修复失效引用按钮');
    fixButton.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await flushPromises();

    expect(
      wrapper.findComponent({ name: 'StaleRefDrawer' }).props('open'),
    ).toBe(true);
    expect(errors).toHaveLength(0);

    wrapper.unmount();
  });
});
