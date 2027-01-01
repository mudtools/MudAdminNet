import type {
  AiPrompt,
  AiPromptReference,
  AiPromptSlot,
} from '@/api/ai/prompt/model';

import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import AiPromptCard from '../ai-prompt-card.vue';
import { createPromptActions } from '../prompt-actions';
import PromptDetailDrawer from '../prompt-detail-drawer.vue';
import PromptModal from '../prompt-modal.vue';
import { findSlot, loadPromptSlots, variableToken } from '../prompt-slots';
import {
  findPromptTemplate,
  promptDomain,
  promptTemplates,
} from '../prompt-templates';

const api = vi.hoisted(() => ({
  aiPromptAdd: vi.fn(),
  aiPromptInfo: vi.fn(),
  aiPromptList: vi.fn(),
  aiPromptRollback: vi.fn(),
  aiPromptSlots: vi.fn(),
  aiPromptUpdate: vi.fn(),
  aiPromptVersions: vi.fn(),
}));

const state = vi.hoisted(() => ({
  close: vi.fn(),
  confirm: vi.fn(),
  getData: vi.fn(),
  lock: vi.fn(),
  drawerLoading: vi.fn(),
  drawerOptions: null as any,
  message: { error: vi.fn(), success: vi.fn() },
  modalLoading: vi.fn(),
  modalOptions: null as any,
  push: vi.fn(),
  validate: vi.fn(),
}));

const slotRows: AiPromptSlot[] = [
  {
    builtInContent:
      '你是对话摘要器。把用户提供的较早对话压缩为不超过 {{suggestChars}} 字。',
    description: '把超出上下文预算的较早对话压成要点',
    displayName: '上下文摘要',
    key: 'chat.context.summary',
    variables: ['suggestChars'],
  },
  {
    builtInContent: '你是检索查询改写器。',
    description: '多轮对话时把追问改写为可独立检索的查询',
    displayName: '检索查询改写',
    key: 'rag.query.condense',
    variables: [],
  },
];

vi.mock('@/api/ai/prompt', () => api);

vi.mock('../data', () => ({
  promptIcon: () => 'lucide:file-text',
}));

vi.mock('@vueuse/core', () => ({
  useClipboard: () => ({ copy: vi.fn() }),
}));

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: state.push }),
}));

vi.mock('@/components', () => {
  const show = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    useVbenDrawer: (options: any) => {
      state.drawerOptions = options;
      return [
        show('BasicDrawer', ['footer', 'size', 'title']),
        {
          close: state.close,
          drawerLoading: state.drawerLoading,
          getData: state.getData,
        },
      ];
    },
    useVbenModal: (options: any) => {
      state.modalOptions = options;
      return [
        show('BasicModal', ['title', 'width']),
        {
          close: state.close,
          getData: state.getData,
          lock: state.lock,
          modalLoading: state.modalLoading,
        },
      ];
    },
  };
});

vi.mock('@/components/global/form', () => {
  const passthrough = (name: string) => ({
    name,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    FormInput: passthrough('FormInput'),
    FormTextArea: passthrough('FormTextArea'),
  };
});

// 只替换时间格式化：其余导出（CLIENT_IDS / FORM_LABEL_COL 等）必须保留真实实现
vi.mock('@mud/foundation', async (importOriginal) => {
  const actual = await importOriginal<Record<string, unknown>>();
  return { ...actual, formatDateTime: () => '2026-02-03 12:05:06' };
});

vi.mock('@mud/ui/icons', () => ({
  IconifyIcon: {
    name: 'IconifyIcon',
    props: ['icon'],
    setup: () => () => null,
  },
}));

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  });
  return {
    Alert: {
      name: 'AntAlert',
      props: ['description', 'message', 'showIcon', 'type'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'alert' }, [
            h('span', { class: 'alert-message' }, props.message),
            slots.description?.() ?? h('span', props.description),
          ]);
      },
    },
    Button: passthrough('AntButton', ['danger', 'size', 'type']),
    Card: passthrough('AntCard', ['size', 'styles']),
    Dropdown: {
      name: 'AntDropdown',
      props: ['menu', 'trigger'],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'dropdown' }, [
            slots.default?.(),
            ...((props.menu?.items ?? []) as any[]).map((item: any) =>
              h(
                'button',
                {
                  'data-menu-key': item.key,
                  onClick: () => props.menu?.onClick?.({ key: item.key }),
                },
                item.label,
              ),
            ),
          ]);
      },
    },
    Empty: {
      name: 'AntEmpty',
      props: ['description'],
      setup(props: any) {
        return () => h('div', { class: 'empty' }, props.description);
      },
    },
    Form: {
      name: 'AntForm',
      props: ['labelCol', 'model'],
      setup(_: unknown, { expose, slots }: any) {
        expose({ resetFields: vi.fn(), validate: state.validate });
        return () => h('div', slots.default?.());
      },
    },
    FormItem: passthrough('AntFormItem', ['label', 'name', 'rules', 'tooltip']),
    Modal: { confirm: vi.fn() },
    Popconfirm: passthrough('AntPopconfirm', ['placement', 'title']),
    Space: passthrough('AntSpace'),
    Spin: passthrough('AntSpin', ['spinning']),
    TabPane: passthrough('AntTabPane', ['forceRender', 'tab']),
    Tabs: passthrough('AntTabs', ['activeKey', 'size']),
    Tag: {
      name: 'AntTag',
      props: ['color'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { class: 'tag', 'data-color': props.color },
            slots.default?.(),
          );
      },
    },
    Tooltip: {
      name: 'AntTooltip',
      props: ['placement', 'title'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { 'data-tooltip': String(props.title ?? '') },
            slots.default?.(),
          );
      },
    },
  };
});

beforeEach(() => {
  vi.clearAllMocks();
  state.drawerOptions = null;
  state.modalOptions = null;
  state.getData.mockReturnValue({ id: 100 });
  state.validate.mockResolvedValue(true);
  api.aiPromptSlots.mockResolvedValue(slotRows);
  api.aiPromptList.mockResolvedValue({ rows: [], total: 0 });
  api.aiPromptVersions.mockResolvedValue([]);
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: state.confirm, error: vi.fn() },
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: state.message,
  });
});

/** 让 promise 链推进到「等待用户确认」的位置 */
async function flush() {
  await new Promise((resolve) => setTimeout(resolve, 0));
}

/** 取第 index 次确认框的入参：没有打开就立即失败，避免用非空断言掩盖漏弹窗 */
function confirmOptions<T>(index = 0): T {
  const call = state.confirm.mock.calls[index];
  if (!call) {
    throw new Error(`第 ${index + 1} 次确认框未打开`);
  }
  return call[0] as T;
}

function slotPrompt(overrides: Partial<AiPrompt> = {}): AiPrompt {
  return {
    content: '使用 {{bogus}} 改写提问',
    id: 100,
    isSlot: true,
    name: '检索查询改写',
    promptKey: 'rag.query.condense',
    remark: null,
    version: 2,
    ...overrides,
  };
}

describe('提示词分类与起步模板', () => {
  it('按提示词标识首段归类，缺失点号时整串即分类', () => {
    expect(promptDomain('rag.query.condense')).toBe('rag');
    expect(promptDomain('system.assistant')).toBe('system');
    expect(promptDomain('assistant')).toBe('assistant');
    expect(promptDomain('  rag.answer ')).toBe('rag');
    expect(promptDomain('')).toBe('');
    expect(promptDomain(undefined)).toBe('');
  });

  it('暂缓模板只在选择器中置灰，仍可被查找命中', () => {
    const pending = promptTemplates.filter((item) => item.pending);
    expect(pending.map((item) => item.id)).toEqual(['document-summary']);
    expect(findPromptTemplate('document-summary')?.promptKey).toBe(
      'document.summary',
    );
    expect(findPromptTemplate('missing')).toBeUndefined();
    expect(findPromptTemplate(null)).toBeUndefined();
  });

  it('变量占位符文本由脚本生成，避免模板解析提前结束', () => {
    expect(variableToken('maxChars')).toBe('{{maxChars}}');
    expect(findSlot(slotRows, ' chat.context.summary ')?.displayName).toBe(
      '上下文摘要',
    );
    expect(findSlot(slotRows, 'system.assistant')).toBeUndefined();
    expect(findSlot(slotRows, '')).toBeUndefined();
  });
});

describe('提示词卡片', () => {
  const baseRecord: AiPrompt = {
    content: '你是企业知识库问答助手。',
    id: 100,
    name: '知识库问答助手',
    promptKey: 'rag.answer',
    remark: '售前示例',
    updateTime: '2026-02-03T04:05:06Z',
    version: 3,
  };

  const translate = (key: string) => {
    if (key === 'pages.common.delete') {
      return '删除';
    }
    return key;
  };

  function buildActions(record: AiPrompt) {
    return createPromptActions(record, {
      canEdit: true,
      canRemove: true,
      onDelete: vi.fn(),
      onDetail: vi.fn(),
      onEdit: vi.fn(),
      t: translate,
    });
  }

  function mountCard(record: AiPrompt) {
    return mount(AiPromptCard, {
      global: {
        directives: { access: {} },
      },
      props: { actions: buildActions(record), record },
    });
  }

  it('槽位标签与引用计数同时给出草稿/已发布分布', () => {
    const wrapper = mountCard({
      ...baseRecord,
      isSlot: true,
      promptKey: 'chat.context.summary',
      referenceDraft: 2,
      referenceDraftStale: 1,
      referencePublished: 1,
    });

    expect(wrapper.text()).toContain('平台槽位');
    expect(wrapper.text()).toContain('已引用 3');
    const tooltips = wrapper
      .findAll('[data-tooltip]')
      .map((node) => node.attributes('data-tooltip'));
    expect(tooltips).toContain('草稿 2 / 已发布 1');
    expect(wrapper.text()).toContain('v3');
  });

  it('槽位卡片用金色标签标识，普通提示词资产不带槽位标签，均不再渲染光晕装饰', () => {
    const slot = mountCard({
      ...baseRecord,
      isSlot: true,
      promptKey: 'chat.context.summary',
    });
    expect(slot.find('[data-color="gold"]').exists()).toBe(true);
    expect(slot.html()).not.toContain('bg-amber-500/10');
    expect(slot.html()).not.toContain('aria-hidden="true"');

    const normal = mountCard(baseRecord);
    expect(normal.find('[data-color="gold"]').exists()).toBe(false);
    expect(normal.html()).not.toContain('bg-sky-500/10');
    expect(normal.html()).not.toContain('aria-hidden="true"');
  });

  it('未被引用时给出未引用占位而不是 0 计数', () => {
    const wrapper = mountCard(baseRecord);

    expect(wrapper.text()).toContain('未引用');
    expect(wrapper.text()).not.toContain('平台槽位');
  });

  it('系统默认提示词不提供删除入口，普通提示词保留', () => {
    const system = mountCard({
      ...baseRecord,
      isSystemPrompt: true,
      promptKey: 'system.assistant',
    });
    expect(system.text()).not.toContain('删除');

    const normal = mountCard(baseRecord);
    expect(normal.text()).toContain('删除');
  });

  it('卡片不直接删除，只把详情/编辑/删除意图抛给父级', async () => {
    const wrapper = mountCard(baseRecord);
    const [first] = wrapper.findAll('button');
    expect(first).toBeDefined();

    await first?.trigger('click');
    expect(wrapper.emitted('detail')?.[0]).toEqual([baseRecord]);
  });
});

describe('提示词编辑弹窗', () => {
  function mountModal() {
    return mount(PromptModal, {
      global: { directives: { access: {} } },
    });
  }

  it('槽位正文提示可用变量并标出白名单之外的变量', async () => {
    api.aiPromptInfo.mockResolvedValue(slotPrompt());
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect((wrapper.vm as any).slot?.key).toBe('rag.query.condense');
    expect((wrapper.vm as any).unknownVariables).toEqual(['bogus']);
    expect(wrapper.find('.alert-message').text()).toContain(
      '保存后立即影响所有使用该槽位的对话',
    );
    expect(wrapper.text()).toContain('检索查询改写（rag.query.condense）');
    expect(wrapper.text()).toContain('该槽位不支持变量');
    expect(wrapper.text()).toContain('未知变量：bogus');
  });

  it('点击变量标签把占位符插入正文', async () => {
    api.aiPromptInfo.mockResolvedValue(
      slotPrompt({
        content: '把较早对话压缩为不超过要点',
        promptKey: 'chat.context.summary',
        name: '上下文摘要',
      }),
    );
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    const tag = wrapper.findAll('.tag').at(0);
    expect(tag?.text()).toBe('{{suggestChars}}');
    await tag?.trigger('click');

    expect((wrapper.vm as any).formData.content).toBe(
      '把较早对话压缩为不超过要点{{suggestChars}}',
    );
    expect((wrapper.vm as any).unknownVariables).toEqual([]);
  });

  it('恢复内置正文需二次确认后才覆盖', async () => {
    api.aiPromptInfo.mockResolvedValue(
      slotPrompt({
        content: '被改坏的正文',
        promptKey: 'chat.context.summary',
        name: '上下文摘要',
      }),
    );
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    const pending = (wrapper.vm as any).restoreBuiltIn();
    await flush();
    const options = confirmOptions<{ onOk: () => void }>();
    expect((wrapper.vm as any).formData.content).toBe('被改坏的正文');
    options.onOk();
    await pending;

    expect((wrapper.vm as any).formData.content).toBe(
      '你是对话摘要器。把用户提供的较早对话压缩为不超过 {{suggestChars}} 字。',
    );
  });

  it('改版打断他人发布时先确认，取消则转去处理引用', async () => {
    api.aiPromptInfo.mockResolvedValue(
      slotPrompt({
        content: '新正文',
        references: [
          {
            agentId: '9',
            agentKey: 'draft-agent',
            agentName: '草稿助手',
            pinnedVersion: 1,
            scope: 'Draft',
          },
          {
            agentId: '10',
            agentKey: 'published-agent',
            agentName: '已发布助手',
            pinnedVersion: 2,
            scope: 'Published',
          },
        ],
      }),
    );
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect((wrapper.vm as any).staleReferences).toHaveLength(1);
    expect(wrapper.text()).toContain('1 个草稿锁定旧版本');

    const pending = (wrapper.vm as any).handleConfirm();
    await flush();
    const options = confirmOptions<{ content: string; onCancel: () => void }>();
    expect(options.content).toContain('草稿助手');
    options.onCancel();
    await pending;

    expect(api.aiPromptUpdate).not.toHaveBeenCalled();
    expect(state.close).toHaveBeenCalled();
    expect(state.push).toHaveBeenCalledWith({
      path: '/ai/agent',
      query: { agentId: '9', agentName: '草稿助手' },
    });
  });

  it('确认影响面后照常保存并带上当前 Version 做 CAS', async () => {
    api.aiPromptInfo.mockResolvedValue(
      slotPrompt({
        content: '新正文',
        references: [
          {
            agentId: '9',
            agentKey: 'draft-agent',
            agentName: '草稿助手',
            pinnedVersion: 1,
            scope: 'Draft',
          },
        ],
      }),
    );
    api.aiPromptUpdate.mockResolvedValue(null);
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    const pending = (wrapper.vm as any).handleConfirm();
    await flush();
    const options = confirmOptions<{ onOk: () => void }>();
    options.onOk();
    await pending;

    expect(api.aiPromptUpdate).toHaveBeenCalledWith(
      expect.objectContaining({ content: '新正文', id: 100, version: 2 }),
    );
  });

  it('从模板新建只做预填，仍走新增接口', async () => {
    state.getData.mockReturnValue({ templateId: 'document-summary' });
    api.aiPromptAdd.mockResolvedValue(101);
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect((wrapper.vm as any).isUpdate).toBe(false);
    expect((wrapper.vm as any).formData).toMatchObject({
      name: '文档摘要助手',
      promptKey: 'document.summary',
    });
    expect((wrapper.vm as any).formData.content).toContain('三层摘要');

    await (wrapper.vm as any).handleConfirm();

    expect(api.aiPromptAdd).toHaveBeenCalledWith(
      expect.objectContaining({ promptKey: 'document.summary' }),
    );
    expect(api.aiPromptUpdate).not.toHaveBeenCalled();
  });

  it('非槽位普通提示词不显示槽位提示与变量区', async () => {
    api.aiPromptInfo.mockResolvedValue(
      slotPrompt({
        content: '自定义正文',
        isSlot: false,
        promptKey: 'custom.support',
      }),
    );
    const wrapper = mountModal();
    await state.modalOptions.onOpenChange(true);

    expect((wrapper.vm as any).slot).toBeUndefined();
    expect((wrapper.vm as any).unknownVariables).toEqual([]);
    expect(wrapper.find('.alert').exists()).toBe(false);
  });
});

describe('提示词详情抽屉', () => {
  function mountDrawer() {
    return mount(PromptDetailDrawer, {
      global: { directives: { access: {} } },
    });
  }

  const draftReference: AiPromptReference = {
    agentId: '9',
    agentKey: 'draft-agent',
    agentName: '草稿助手',
    pinnedVersion: 1,
    scope: 'Draft',
  };
  const archivedReference: AiPromptReference = {
    agentId: '10',
    agentKey: 'published-agent',
    agentName: '已发布助手',
    pinnedVersion: null,
    scope: 'Archived',
  };
  const detail: AiPrompt = {
    content: '你是检索查询改写器。',
    id: 100,
    isSlot: true,
    name: '检索查询改写',
    promptKey: 'rag.query.condense',
    references: [draftReference, archivedReference],
    version: 2,
  };

  it('引用页签列出作用域与锁定版本，并提供去处理深链', async () => {
    api.aiPromptInfo.mockResolvedValue(detail);
    const wrapper = mountDrawer();
    await state.drawerOptions.onOpenChange(true);

    expect(wrapper.text()).toContain('草稿');
    expect(wrapper.text()).toContain('归档');
    expect(wrapper.text()).toContain('锁定 v1');

    (wrapper.vm as any).openAgent(draftReference);
    expect(state.close).toHaveBeenCalled();
    expect(state.push).toHaveBeenCalledWith({
      path: '/ai/agent',
      query: { agentId: '9', agentName: '草稿助手' },
    });
  });

  it('旧版正文按需拉取，避免一次传全部历史正文', async () => {
    api.aiPromptInfo.mockResolvedValue(detail);
    api.aiPromptVersions
      .mockResolvedValueOnce([
        { contentLength: 12, name: '检索查询改写', version: 2 },
        { content: null, contentLength: 10, name: '检索查询改写', version: 1 },
      ])
      .mockResolvedValueOnce([
        {
          content: '第一版正文',
          contentLength: 10,
          name: '检索查询改写',
          version: 1,
        },
      ]);
    const wrapper = mountDrawer();
    await state.drawerOptions.onOpenChange(true);

    await (wrapper.vm as any).previewVersion({
      content: null,
      contentLength: 10,
      name: '检索查询改写',
      version: 1,
    });

    expect(api.aiPromptVersions).toHaveBeenLastCalledWith(100, 1);
    expect((wrapper.vm as any).previewContent).toBe('第一版正文');
  });

  it('回滚提交当前 Version，把历史正文当作新编辑', async () => {
    api.aiPromptInfo.mockResolvedValue(detail);
    api.aiPromptVersions.mockResolvedValue([]);
    api.aiPromptRollback.mockResolvedValue(null);
    const wrapper = mountDrawer();
    await state.drawerOptions.onOpenChange(true);

    (wrapper.vm as any).rollback({
      contentLength: 10,
      name: '检索查询改写',
      version: 1,
    });
    const options = confirmOptions<{
      content: string;
      onOk: () => Promise<void>;
    }>();
    expect(options.content).toContain('用 v1 的正文覆盖当前内容');
    await options.onOk();

    expect(api.aiPromptRollback).toHaveBeenCalledWith(100, {
      expectedVersion: 2,
      version: 1,
    });
    expect(state.message.success).toHaveBeenCalled();
    expect(wrapper.emitted('reload')).toBeTruthy();
  });

  it('槽位正文标出白名单之外的变量', async () => {
    api.aiPromptInfo.mockResolvedValue({
      ...detail,
      content: '使用 {{bogus}} 改写',
    });
    const wrapper = mountDrawer();
    await state.drawerOptions.onOpenChange(true);

    expect((wrapper.vm as any).unknownVariables).toEqual(['bogus']);
    expect(wrapper.text()).toContain('未知变量：bogus');
  });
});

describe('槽位清单缓存', () => {
  it('进程内复用同一份清单，避免每次开窗都请求', async () => {
    const first = await loadPromptSlots();
    const second = await loadPromptSlots();

    expect(first).toBe(second);
    expect(first.map((slot) => slot.key)).toEqual([
      'chat.context.summary',
      'rag.query.condense',
    ]);
  });

  // 放在最后：vi.resetModules() 会让后续 import 重建模块图
  it('加载失败不缓存，重试可恢复', async () => {
    vi.resetModules();
    const fresh = await import('../prompt-slots');

    api.aiPromptSlots.mockRejectedValueOnce(new Error('boom'));
    await expect(fresh.loadPromptSlots()).resolves.toEqual([]);

    api.aiPromptSlots.mockResolvedValue(slotRows);
    await expect(fresh.loadPromptSlots()).resolves.toEqual(slotRows);
  });
});
