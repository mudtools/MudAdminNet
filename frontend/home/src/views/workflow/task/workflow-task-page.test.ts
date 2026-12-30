/* eslint-disable vue/one-component-per-file */

import type { WorkflowTaskPanel } from '@mud/workflow/core';
import type { WorkflowApiResolver } from '@mud/workflow/views';

import { createApp, defineComponent, h, nextTick } from 'vue';

import { WorkflowProvider } from '@mud/workflow/provider';
import { afterEach, describe, expect, it, vi } from 'vitest';

import WorkflowTaskPage from './workflow-task-page.vue';

const mocks = vi.hoisted(() => ({
  messageError: vi.fn(),
  push: vi.fn(),
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: mocks.push }),
}));

vi.mock('antdv-next', () => ({
  message: { error: mocks.messageError },
}));

vi.mock('@mud/ui/business', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Page: defineComponent({
      setup(_, { slots }) {
        return () =>
          h('div', [
            h('header', slots.extra?.()),
            h('main', slots.default?.()),
          ]);
      },
    }),
    SearchForm: defineComponent({
      props: {
        advancedMode: { default: 'inline', type: String },
        fields: { default: () => [], type: Array },
        variant: { default: 'card', type: String },
      },
      setup(props) {
        return () =>
          h('form', {
            'data-advanced-mode': props.advancedMode,
            'data-fields': JSON.stringify(props.fields),
            'data-variant': props.variant,
          });
      },
    }),
  };
});

vi.mock('@mud/workflow/views', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    LeaveDescription: defineComponent({
      props: {
        businessId: { required: true, type: String },
      },
      setup(props) {
        return () => h('div', { 'data-business-form': true }, props.businessId);
      },
    }),
    WorkflowReadonlyForm: defineComponent({
      props: {
        projection: { required: true, type: Object },
      },
      setup(props) {
        return () =>
          h('div', {
            'data-projection': JSON.stringify(props.projection),
            'data-readonly-form': true,
          });
      },
    }),
  };
});

const projection = {
  businessRoute: '/workflow/leave/start',
  form: { fields: [], invalidReason: null },
  item: { businessId: 'leave:1' },
};

const TaskView = defineComponent({
  setup(_, { slots }) {
    return () =>
      h('section', [
        slots.filters?.({
          draft: {},
          reset: () => {},
          search: () => {},
        }),
        slots.form?.({ projection }),
      ]);
  },
});

const mounted: ReturnType<typeof createApp>[] = [];

async function mountView(
  hasAccess: (codes: string[]) => boolean,
  panel?: undefined | WorkflowTaskPanel,
) {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(
    defineComponent({
      setup() {
        return () =>
          h(
            WorkflowProvider,
            { api: {} as WorkflowApiResolver, hasAccess },
            {
              default: () =>
                h(
                  WorkflowTaskPage,
                  panel ? { panel, view: TaskView } : { view: TaskView },
                ),
            },
          );
      },
    }),
  );
  app.mount(root);
  mounted.push(app);
  await nextTick();
  return root;
}

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
  vi.clearAllMocks();
});

describe('工作流任务业务表单', () => {
  it('搜索栏挂载到页头，不占用内容区', async () => {
    const root = await mountView(vi.fn(() => true));
    await nextTick();

    const form = root.querySelector('header form');
    expect(form).not.toBeNull();
    expect(form?.getAttribute('data-advanced-mode')).toBe('popover');
    expect(form?.getAttribute('data-variant')).toBe('plain');
    expect(root.querySelector('main form')).toBeNull();
  });

  it('有请假详情权限时渲染业务表单', async () => {
    const hasAccess = vi.fn(() => true);
    const root = await mountView(hasAccess);

    expect(root.querySelector('[data-business-form]')?.textContent).toBe(
      'leave:1',
    );
    expect(root.querySelector('[data-readonly-form]')).toBeNull();
    expect(hasAccess).toHaveBeenCalledWith(['workflow:leave:query']);
  });

  it('无请假详情权限时保留流程只读投影', async () => {
    const hasAccess = vi.fn(() => false);
    const root = await mountView(hasAccess);

    expect(root.querySelector('[data-business-form]')).toBeNull();
    expect(
      root
        .querySelector('[data-readonly-form]')
        ?.getAttribute('data-projection'),
    ).toBe(JSON.stringify(projection.form));
    expect(hasAccess).toHaveBeenCalledWith(['workflow:leave:query']);
  });
});

function readFieldNames(root: HTMLElement) {
  const form = root.querySelector('header form');
  const fields = JSON.parse(form?.getAttribute('data-fields') ?? '[]') as {
    name: string;
  }[];
  return fields.map((field) => field.name);
}

describe('任务列表时间范围筛选', () => {
  it.each([
    ['未指定 panel', undefined],
    ['panel 为 instances', 'instances'],
  ])('%s时不提供时间范围筛选', async (_label, panel) => {
    const root = await mountView(
      vi.fn(() => true),
      panel as undefined | WorkflowTaskPanel,
    );
    await nextTick();

    expect(readFieldNames(root)).not.toContain('submitTime');
  });

  it.each(['waiting', 'finished', 'copies'] as WorkflowTaskPanel[])(
    'panel 为 %s 时提供时间范围筛选',
    async (panel) => {
      const root = await mountView(
        vi.fn(() => true),
        panel,
      );
      await nextTick();

      expect(readFieldNames(root)).toContain('submitTime');
    },
  );
});
