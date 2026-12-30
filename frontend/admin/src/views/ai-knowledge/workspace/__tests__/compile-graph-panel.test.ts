import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import CompileGraphPanel from '../compile-graph-panel.vue';

const state = vi.hoisted(() => ({
  allowed: new Set<string>(['ai:knowledge:edit']),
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
  useMudI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('antdv-next', async () => {
  const { h: vueH } = await import('vue');
  const passthrough = (name: string) => ({
    name,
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
    Segmented: {
      name: 'Segmented',
      props: ['disabled', 'options', 'value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          vueH(
            'div',
            {
              class: 'segmented',
              'data-disabled': String(Boolean(props.disabled)),
              'data-value': String(props.value),
            },
            (props.options ?? []).map((option: any) =>
              vueH(
                'button',
                {
                  class: 'seg-option',
                  'data-selected': String(props.value === option.value),
                  'data-value': option.value,
                  disabled: props.disabled,
                  onClick: () => emit('update:value', option.value),
                },
                option.label,
              ),
            ),
          );
      },
    },
    Spin: passthrough('Spin'),
    Tag: passthrough('Tag'),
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
    claimsOverridden: false,
    compileEnabled: false,
    compileOverridden: false,
    globalClaimsEnabled: true,
    globalCompileEnabled: false,
    globalGraphEnabled: false,
    globalOntologyEnabled: false,
    graphEnabled: false,
    graphOverridden: false,
    id: '77',
    ontologyEnabled: false,
    ontologyOverridden: false,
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
    readyCount: 1,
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

/** 四个三态控件按「文档编译 / 知识图谱 / 知识本体 / 事实断言」顺序排列 */
function segmentedAt(wrapper: ReturnType<typeof mount>, index: number) {
  const found = wrapper.findAll('.segmented')[index];
  if (!found) {
    throw new Error(`缺少第 ${index} 个三态控件`);
  }
  return found;
}

async function choose(
  segmented: ReturnType<typeof segmentedAt>,
  value: string,
) {
  const option = segmented
    .findAll('.seg-option')
    .find((item) => item.attributes('data-value') === value);
  if (!option) {
    throw new Error(`三态控件缺少选项 ${value}`);
  }
  await option.trigger('click');
}

function saveButton(wrapper: ReturnType<typeof mount>) {
  return wrapper
    .findAll('button.btn')
    .find((button) => button.text().trim() === '保存设置');
}

function adjustButton(wrapper: ReturnType<typeof mount>) {
  return wrapper
    .findAll('button.btn')
    .find((button) => button.text().trim() === '调整设置');
}

/** 设置区默认折叠，断言开关前先展开 */
async function openSettings(wrapper: ReturnType<typeof mount>) {
  await adjustButton(wrapper)?.trigger('click');
  await flushPromises();
}

function countsToggle(wrapper: ReturnType<typeof mount>) {
  return wrapper
    .findAll('button.btn')
    .find((button) => button.text().trim() === '查看计数');
}

async function toggleCounts(wrapper: ReturnType<typeof mount>) {
  await countsToggle(wrapper)?.trigger('click');
  await flushPromises();
}

beforeEach(() => {
  state.allowed = new Set(['ai:knowledge:edit']);
  api.aiKnowledgeCompileSettings.mockReset();
  api.aiKnowledgeGraphSummary.mockReset();
  api.aiKnowledgeUpdateCompileSettings.mockReset();
});

describe('compile-graph-panel 三态编译开关', () => {
  it('折叠态只占一行摘要，展开后收敛规则不变且计数标注历史产物', async () => {
    const wrapper = await mountPanel();

    // 默认折叠：三态控件不占首屏，摘要行给出主开关有效值与来源
    expect(wrapper.findAll('.segmented')).toHaveLength(0);
    expect(wrapper.text()).toContain('文档编译 未开启');

    await openSettings(wrapper);
    expect(segmentedAt(wrapper, 0).attributes('data-disabled')).toBe('false');
    expect(segmentedAt(wrapper, 1).attributes('data-disabled')).toBe('true');
    expect(segmentedAt(wrapper, 2).attributes('data-disabled')).toBe('true');
    expect(segmentedAt(wrapper, 3).attributes('data-disabled')).toBe('true');
    // 全局默认关闭：状态条说明来源是全局而不是本库
    expect(
      segmentedAt(wrapper, 0).element.parentElement?.textContent,
    ).toContain('pages.ai.knowledge.compileSourceGlobal');
    expect(wrapper.text()).toContain('总开关当前关闭');

    // 计数默认收起，展开后明确标注历史产物口径
    expect(wrapper.text()).not.toContain('总开关关闭：以上为历史产物计数');
    await toggleCounts(wrapper);
    expect(wrapper.text()).toContain('总开关关闭：以上为历史产物计数');
  });

  it('本库显式关闭时状态来源显示为本库设置', async () => {
    const wrapper = await mountPanel(
      settings({ compileEnabled: false, compileOverridden: true }),
    );
    await openSettings(wrapper);

    expect(
      segmentedAt(wrapper, 0).element.parentElement?.textContent,
    ).toContain('pages.ai.knowledge.compileSourceLibrary');
  });

  it('主开关切到开启后子项可用，保存提交显式值并自动收起', async () => {
    const wrapper = await mountPanel();
    await openSettings(wrapper);

    await choose(segmentedAt(wrapper, 0), 'on');
    await flushPromises();

    expect(segmentedAt(wrapper, 1).attributes('data-disabled')).toBe('false');

    const save = saveButton(wrapper);
    expect(save?.attributes('disabled')).toBeUndefined();

    await save?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeUpdateCompileSettings).toHaveBeenCalledWith('77', {
      claimsEnabled: null,
      compileEnabled: true,
      graphEnabled: null,
      ontologyEnabled: null,
      version: 3,
    });
    // 保存成功后回到一行摘要，摘要随新有效值更新
    expect(wrapper.findAll('.segmented')).toHaveLength(0);
    expect(wrapper.text()).toContain('文档编译 已开启');
  });

  it('选择跟随全局即清除库级覆盖（提交 null）', async () => {
    const wrapper = await mountPanel(
      settings({
        claimsEnabled: true,
        claimsOverridden: true,
        compileEnabled: false,
        compileOverridden: true,
        graphEnabled: true,
        graphOverridden: true,
        ontologyEnabled: false,
        ontologyOverridden: true,
      }),
    );
    await openSettings(wrapper);

    // 初始草稿应还原为库级显式值
    expect(segmentedAt(wrapper, 0).attributes('data-value')).toBe('off');
    expect(segmentedAt(wrapper, 1).attributes('data-value')).toBe('on');
    expect(segmentedAt(wrapper, 2).attributes('data-value')).toBe('off');
    expect(segmentedAt(wrapper, 3).attributes('data-value')).toBe('on');

    await choose(segmentedAt(wrapper, 0), 'on');
    await choose(segmentedAt(wrapper, 1), 'inherit');
    await choose(segmentedAt(wrapper, 2), 'inherit');
    await choose(segmentedAt(wrapper, 3), 'inherit');
    await choose(segmentedAt(wrapper, 0), 'inherit');
    await flushPromises();

    const save = saveButton(wrapper);
    await save?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeUpdateCompileSettings).toHaveBeenCalledWith('77', {
      claimsEnabled: null,
      compileEnabled: null,
      graphEnabled: null,
      ontologyEnabled: null,
      version: 3,
    });
  });

  it('无编辑权限时不允许展开设置区', async () => {
    state.allowed = new Set();
    const wrapper = await mountPanel();

    expect(adjustButton(wrapper)?.attributes('disabled')).toBeDefined();
    expect(wrapper.findAll('.segmented')).toHaveLength(0);
    expect(saveButton(wrapper)).toBeUndefined();
  });

  it('openSettings 有权限时展开、无权限时拒绝且不渲染控件', async () => {
    const allowed = await mountPanel();
    expect((allowed.vm as any).openSettings()).toBe(true);
    await allowed.vm.$nextTick();
    expect(allowed.findAll('.segmented')).toHaveLength(4);

    state.allowed = new Set();
    const denied = await mountPanel();
    expect((denied.vm as any).openSettings()).toBe(false);
    expect(denied.findAll('.segmented')).toHaveLength(0);
  });
});
