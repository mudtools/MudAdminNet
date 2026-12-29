import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CompileGraphPanel from '../compile-graph-panel.vue';

const state = vi.hoisted(() => ({
  allowed: new Set<string>(['ai:knowledge:edit']),
  changed: 0,
}));

const api = vi.hoisted(() => ({
  aiKnowledgeCompileSettings: vi.fn(),
  aiKnowledgeGraphSummary: vi.fn(),
  aiKnowledgeUpdateCompileSettings: vi.fn(),
}));
vi.mock('@/api/ai/knowledge', () => api);

vi.mock('@/components/access', () => ({
  useAccess: () => ({
    hasAccessByCodes: (codes: string[]) =>
      codes.some((code) => state.allowed.has(code)),
  }),
}));

vi.mock('vue-router', () => ({ useRouter: () => ({ push: vi.fn() }) }));

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('@antdv-next/icons', () => {
  const icon = { name: 'Icon', setup: () => () => null };
  return { ReloadOutlined: icon };
});

vi.mock('antdv-next', async () => {
  const { h: vueH } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () =>
        vueH('div', { class: name.toLowerCase() }, slots.default?.());
    },
  });
  return {
    Button: {
      name: 'Button',
      props: ['disabled', 'loading', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          vueH(
            'button',
            {
              class: 'btn',
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          );
      },
    },
    message: { error: vi.fn(), success: vi.fn() },
    Spin: passthrough('Spin', ['spinning']),
    Switch: {
      name: 'Switch',
      props: ['checked', 'disabled', 'size'],
      emits: ['update:checked'],
      setup(props: any, { emit }: any) {
        return () =>
          vueH('button', {
            class: 'switch',
            'data-checked': String(Boolean(props.checked)),
            'data-disabled': String(Boolean(props.disabled)),
            onClick: () => emit('update:checked', !props.checked),
          });
      },
    },
    Tag: passthrough('Tag', ['color', 'size']),
    Tooltip: {
      name: 'Tooltip',
      props: ['title'],
      setup(props: any, { slots }: any) {
        return () =>
          vueH('span', { 'data-tip': props.title ?? '' }, slots.default?.());
      },
    },
  };
});

function settings(overrides: Record<string, unknown> = {}) {
  return {
    claimsEnabled: false,
    compileEnabled: false,
    compileOverridden: false,
    graphEnabled: true,
    id: '77',
    ontologyEnabled: false,
    version: 3,
    ...overrides,
  } as any;
}

function summary() {
  return {
    assertionCount: 4,
    documentCount: 2,
    entityCount: 9,
    extractionSkippedCount: 1,
    graphEnabled: true,
    ontologyEnabled: false,
    readyDocumentCount: 1,
    relationCount: 6,
  } as any;
}

async function mountPanel(payload = settings()) {
  api.aiKnowledgeCompileSettings.mockResolvedValue(payload);
  api.aiKnowledgeGraphSummary.mockResolvedValue(summary());
  api.aiKnowledgeUpdateCompileSettings.mockImplementation(async (_id, body) =>
    settings({ ...body, version: 4 }),
  );
  const wrapper = mount(CompileGraphPanel, {
    props: { knowledgeId: '77', refreshToken: 0 },
  });
  await flushPromises();
  return wrapper;
}

function switches(wrapper: ReturnType<typeof mount>) {
  return wrapper.findAll('button.switch');
}

/** 按下标取开关，缺失即失败，避免可选链断言 */
function switchAt(wrapper: ReturnType<typeof mount>, index: number) {
  const found = switches(wrapper)[index];
  if (!found) {
    throw new Error(`缺少第 ${index} 个开关`);
  }
  return found;
}

beforeEach(() => {
  state.changed = 0;
  api.aiKnowledgeCompileSettings.mockReset();
  api.aiKnowledgeGraphSummary.mockReset();
  api.aiKnowledgeUpdateCompileSettings.mockReset();
});

describe('compile-graph-panel 库级总开关', () => {
  it('总开关关闭时子开关禁用并给出提示', async () => {
    const wrapper = await mountPanel();

    expect(switchAt(wrapper, 0).attributes('data-disabled')).toBe('false');
    expect(switchAt(wrapper, 1).attributes('data-disabled')).toBe('true');
    expect(switchAt(wrapper, 2).attributes('data-disabled')).toBe('true');
    expect(switchAt(wrapper, 3).attributes('data-disabled')).toBe('true');
    expect(wrapper.text()).toContain('编译总开关已关闭');
  });

  it('开启总开关后子开关可用，保存提交草稿值并通知上层', async () => {
    const wrapper = await mountPanel(
      settings({ compileEnabled: false, compileOverridden: true }),
    );
    const master = switchAt(wrapper, 0);

    await master.trigger('click');
    await flushPromises();

    expect(switchAt(wrapper, 1).attributes('data-disabled')).toBe('false');

    const save = wrapper
      .findAll('button.btn')
      .find((button) => button.text().trim() === '保存设置');
    expect(save?.attributes('disabled')).toBeUndefined();

    await save?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeUpdateCompileSettings).toHaveBeenCalledWith('77', {
      claimsEnabled: false,
      compileEnabled: true,
      graphEnabled: true,
      ontologyEnabled: false,
      version: 3,
    });
  });

  it('无编辑权限时不允许切换与保存', async () => {
    state.allowed = new Set();
    const wrapper = await mountPanel();

    expect(switchAt(wrapper, 0).attributes('data-disabled')).toBe('true');
    const save = wrapper
      .findAll('button.btn')
      .find((button) => button.text().trim() === '保存设置');
    expect(save?.attributes('disabled')).toBeDefined();
  });
});
