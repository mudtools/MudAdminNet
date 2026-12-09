/* eslint-disable vue/one-component-per-file -- 完整设计器回归用例 */
import type { DefJson } from '@mud/contracts/workflow';

import { config, flushPromises, mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import {
  handlerFeedback,
  queryDefById,
  saveDesignerJson,
} from '@/api/workflow/designer';
import { flowFormFields, flowFormVersions } from '@/api/workflow/form';
import { createEmptyDocument, serializeDocument } from '@mud/workflow/core';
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

function editorOf(wrapper: ReturnType<typeof mountDesigner>['wrapper']) {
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
    expect(wrapper.text()).toContain('当前为无表单流程');

    const editor = editorOf(wrapper);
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

    const basicTab = wrapper
      .findAll('button')
      .find((button) => button.text() === '基础设置');
    if (!basicTab) throw new Error('未找到基础设置页签');
    await basicTab.trigger('click');
    await flushPromises();
    expect(
      wrapper.findComponent({ name: 'FlowPropertiesPanel' }).exists(),
    ).toBe(true);

    const editor = editorOf(wrapper);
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
});
