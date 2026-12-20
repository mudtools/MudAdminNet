import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SkillDetailDrawer from '../skill-detail-drawer.vue';

const api = vi.hoisted(() => ({
  aiSkillInfo: vi.fn(),
  aiSkillReferences: vi.fn(),
  aiSkillRemoveVersions: vi.fn(),
  aiSkillResourceContent: vi.fn(),
  aiSkillRollback: vi.fn(),
  aiSkillVersionDetail: vi.fn(),
  aiSkillVersionDownloadUrl: vi.fn(),
  aiSkillVersions: vi.fn(),
}));

const router = vi.hoisted(() => ({ push: vi.fn() }));
const downloadByUrl = vi.hoisted(() => vi.fn());
const clipboard = vi.hoisted(() => ({ copy: vi.fn() }));
const confirm = vi.hoisted(() => vi.fn());
const message = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('@/api/ai/skill', () => api);
vi.mock('vue-router', () => ({ useRouter: () => router }));
vi.mock('@/utils/file/download', () => ({ downloadByUrl }));
vi.mock('@vueuse/core', () => ({ useClipboard: () => clipboard }));
vi.mock('@antdv-next/x-markdown', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    XMarkdown: defineComponent({
      name: 'XMarkdown',
      props: ['content'],
      setup: (props: any) => () =>
        h('div', { class: 'x-markdown-stub' }, props.content),
    }),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string, props: string[] = []) =>
    defineComponent({
      name,
      props,
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    });
  return {
    Button: defineComponent({
      name: 'AntButton',
      props: ['danger', 'disabled', 'icon', 'loading', 'size', 'title', 'type'],
      emits: ['click'],
      setup:
        (props: any, { emit, slots }: any) =>
        () =>
          h(
            'button',
            {
              disabled: props.disabled,
              title: props.title,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          ),
    }),
    Drawer: defineComponent({
      name: 'AntDrawer',
      props: ['open', 'title', 'width'],
      emits: ['update:open'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          props.open
            ? h('div', { class: 'drawer' }, [
                h('div', { class: 'drawer-title' }, props.title),
                slots.default?.(),
              ])
            : null,
    }),
    Empty: defineComponent({
      name: 'AntEmpty',
      props: ['description'],
      setup: (props: any) => () =>
        h('div', { class: 'empty' }, props.description),
    }),
    Spin: passthrough('AntSpin', ['delay', 'size', 'spinning']),
    Tag: defineComponent({
      name: 'AntTag',
      props: ['color'],
      setup:
        (props: any, { slots }: any) =>
        () =>
          h(
            'span',
            { class: 'tag', 'data-color': props.color },
            slots.default?.(),
          ),
    }),
  };
});

const skill = {
  activeReferenceCount: 1,
  createTime: '2026-01-01 09:00:00',
  description: '生成周报的技能',
  id: '501',
  latestVersionId: '702',
  latestVersionNo: 2,
  name: 'report-helper',
  remark: '补充模板',
  resourceCount: 2,
  sha256: 'abcdef0123456789abcdef',
  sizeBytes: 2048,
  status: '0' as const,
  updateTime: '2026-02-01 09:00:00',
  versionCount: 2,
};

const versions = [
  {
    activeReferenceCount: 1,
    createBy: 'admin',
    createTime: '2026-02-01 09:00:00',
    description: '新描述',
    id: '702',
    isLatest: true,
    remark: '在线编辑',
    resourceCount: 2,
    sha256: '22222222abcdef',
    sizeBytes: 2048,
    source: 'Edit' as const,
    versionNo: 2,
  },
  {
    activeReferenceCount: 0,
    createBy: 'admin',
    createTime: '2026-01-01 09:00:00',
    description: '旧描述',
    id: '701',
    isLatest: false,
    remark: null,
    resourceCount: 1,
    sha256: '11111111abcdef',
    sizeBytes: 1024,
    source: 'Upload' as const,
    versionNo: 1,
  },
];

const detailV2 = {
  activeReferenceCount: 1,
  content: '# 新版\n\n正文',
  createBy: 'admin',
  createTime: '2026-02-01 09:00:00',
  description: '新描述',
  id: '702',
  isLatest: true,
  remark: '在线编辑',
  resourceDetails: [
    { bytes: 12, path: 'assets/template.csv', summary: '周报模板' },
    { bytes: 34, path: 'assets/logo.png', summary: null },
  ],
  sha256: '22222222abcdef',
  sizeBytes: 2048,
  skillId: '501',
  skillName: 'report-helper',
  source: 'Edit' as const,
  versionNo: 2,
};

const detailV1 = {
  activeReferenceCount: 0,
  content: '# 旧版\n\n正文',
  createBy: 'admin',
  createTime: '2026-01-01 09:00:00',
  description: '旧描述',
  id: '701',
  isLatest: false,
  remark: null,
  resourceDetails: [],
  sha256: '11111111abcdef',
  sizeBytes: 1024,
  skillId: '501',
  skillName: 'report-helper',
  source: 'Upload' as const,
  versionNo: 1,
};

const metadata = {
  boundTools: ['business:query_contract'],
  intents: ['合同审查'],
  mcpServerIds: ['9001'],
  priority: 10,
  requiredPermissions: ['document:document:upload'],
  tags: ['合同', '法务'],
  variables: ['user_name', 'current_date'],
  version: '1.2.0',
};

const references = [
  {
    agentId: '9',
    agentKey: 'assistant',
    agentName: '草稿助手',
    agentVersionId: 'v9',
    agentVersionNo: 1,
    agentVersionStatus: 'Draft',
    skillVersionId: '702',
    skillVersionNo: 2,
  },
  {
    agentId: '10',
    agentKey: 'old-assistant',
    agentName: '归档助手',
    agentVersionId: 'v10',
    agentVersionNo: 1,
    agentVersionStatus: 'Archived',
    skillVersionId: '701',
    skillVersionNo: 1,
  },
];

beforeEach(() => {
  vi.clearAllMocks();
  api.aiSkillInfo.mockResolvedValue(skill);
  api.aiSkillVersions.mockResolvedValue(versions);
  api.aiSkillVersionDetail.mockImplementation((id: string) =>
    Promise.resolve(id === '702' ? detailV2 : detailV1),
  );
  api.aiSkillReferences.mockResolvedValue(references);
  api.aiSkillVersionDownloadUrl.mockResolvedValue('https://oss/demo.zip');
  api.aiSkillRemoveVersions.mockResolvedValue(undefined);
  api.aiSkillRollback.mockResolvedValue({
    ...detailV2,
    content: '# 旧版\n\n正文',
    id: '703',
    isLatest: true,
    remark: null,
    source: 'Rollback',
    versionNo: 3,
  });
  api.aiSkillResourceContent.mockResolvedValue({
    bytes: 12,
    content: 'name,value\nweekly,1',
    path: 'assets/template.csv',
  });
  clipboard.copy.mockResolvedValue(undefined);
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm, error: vi.fn() },
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: message,
  });
});

async function mountDrawer() {
  const wrapper = mount(SkillDetailDrawer, {
    attachTo: document.body,
    global: { directives: { access: {} } },
    props: { open: true, skillId: '501' },
  });
  await flushPromises();
  return wrapper;
}

const buttonByText = (
  wrapper: ReturnType<typeof mount>,
  text: string,
  root: Element | ReturnType<typeof mount> = wrapper.element,
) => {
  const scope = 'element' in (root as any) ? (root as any).element : root;
  const buttons = Array.from(
    (scope as Element).querySelectorAll('button'),
  ) as HTMLButtonElement[];
  return buttons.find((button) => button.textContent?.trim() === text);
};

function need<T>(value: T | undefined, label: string): T {
  if (value === undefined) {
    throw new Error(`缺少预期的测试数据：${label}`);
  }
  return value;
}

describe('AI 技能详情抽屉', () => {
  it('打开即加载技能与版本，展示概览并支持编辑与下载最新版本', async () => {
    const wrapper = await mountDrawer();

    expect(api.aiSkillInfo).toHaveBeenCalledWith('501');
    expect(api.aiSkillVersions).toHaveBeenCalledWith('501');
    expect(wrapper.text()).toContain('report-helper');
    expect(wrapper.text()).toContain('共 2 个版本 · 1 个活动引用');
    expect(wrapper.text()).toContain('生成周报的技能');
    expect(wrapper.text()).toContain('补充模板');
    expect(wrapper.text()).toContain('2.0 KB');

    buttonByText(wrapper, '编辑 SKILL.md')?.click();
    await flushPromises();
    expect(wrapper.emitted('edit')?.[0]?.[0]).toMatchObject({ id: '501' });

    buttonByText(wrapper, '下载')?.click();
    await flushPromises();
    expect(api.aiSkillVersionDownloadUrl).toHaveBeenCalledWith('702');
    expect(downloadByUrl).toHaveBeenCalledWith({
      fileName: 'report-helper-v2.zip',
      url: 'https://oss/demo.zip',
    });
  });

  it('版本历史展示来源与提示，最新版本禁删、活动引用版本禁删', async () => {
    const wrapper = await mountDrawer();
    buttonByText(wrapper, '版本历史')?.click();
    await flushPromises();

    const rows = wrapper.findAll('.version-row');
    expect(rows).toHaveLength(2);
    expect(need(rows[0], '最新版本行').text()).toContain('v2');
    expect(need(rows[0], '最新版本行').text()).toContain('最新');
    expect(need(rows[0], '最新版本行').text()).toContain('编辑');
    expect(need(rows[0], '最新版本行').text()).toContain('1 个活动引用');
    expect(need(rows[1], '历史版本行').text()).toContain('上传');

    const latestButtons = Array.from(
      need(rows[0], '最新版本行').element.querySelectorAll('button'),
    ) as HTMLButtonElement[];
    expect(
      buttonByText(wrapper, '回滚', need(rows[0], '最新版本行').element)
        ?.disabled,
    ).toBe(true);
    expect(
      buttonByText(wrapper, '删除', need(rows[0], '最新版本行').element)
        ?.disabled,
    ).toBe(true);
    expect(latestButtons.length).toBeGreaterThan(0);
    expect(need(rows[0], '最新版本行').text()).toContain('最新版本不可删除');

    // 历史版本无引用可删，但对比上一版在最早版本上不可用
    expect(
      buttonByText(wrapper, '删除', need(rows[1], '历史版本行').element)
        ?.disabled,
    ).toBe(false);
    expect(
      buttonByText(wrapper, '对比上一版', need(rows[1], '历史版本行').element)
        ?.disabled,
    ).toBe(true);
  });

  it('查看正文可在 Markdown 预览与原文间切换，并预览白名单文本资源', async () => {
    const wrapper = await mountDrawer();
    buttonByText(wrapper, '版本历史')?.click();
    await flushPromises();

    const rows = wrapper.findAll('.version-row');
    buttonByText(
      wrapper,
      '查看正文',
      need(rows[0], '最新版本行').element,
    )?.click();
    await flushPromises();

    expect(api.aiSkillVersionDetail).toHaveBeenCalledWith('702');
    expect(wrapper.find('.version-detail').exists()).toBe(true);
    expect(wrapper.find('.x-markdown-stub').text()).toContain('# 新版');

    buttonByText(wrapper, '查看原文', wrapper)?.click();
    await flushPromises();
    expect(wrapper.find('.version-raw').text()).toBe('# 新版\n\n正文');

    const detail = wrapper.find('.version-detail');
    expect(buttonByText(wrapper, '预览', detail.element)?.disabled).toBe(false);
    const previewButtons = Array.from(
      detail.element.querySelectorAll('button'),
    ).filter(
      (button) => button.textContent?.trim() === '预览',
    ) as HTMLButtonElement[];
    expect(previewButtons[1]?.disabled).toBe(true);

    buttonByText(wrapper, '预览', detail.element)?.click();
    await flushPromises();

    expect(api.aiSkillResourceContent).toHaveBeenCalledWith(
      '702',
      'assets/template.csv',
    );
    expect(wrapper.find('.resource-preview').text()).toContain(
      'name,value\nweekly,1',
    );
  });

  it('对比上一版加载相邻版本并展示新增/删除/未变化行', async () => {
    const wrapper = await mountDrawer();
    buttonByText(wrapper, '版本历史')?.click();
    await flushPromises();

    const rows = wrapper.findAll('.version-row');
    buttonByText(
      wrapper,
      '对比上一版',
      need(rows[0], '最新版本行').element,
    )?.click();
    await flushPromises();

    expect(api.aiSkillVersionDetail).toHaveBeenCalledWith('701');
    expect(api.aiSkillVersionDetail).toHaveBeenCalledWith('702');
    const panel = wrapper.find('.compare-panel');
    expect(panel.exists()).toBe(true);
    expect(panel.text()).toContain('版本对比：v1 → v2');
    expect(panel.findAll('.diff-add').map((item) => item.text())).toContain(
      '+ # 新版',
    );
    expect(panel.findAll('.diff-remove').map((item) => item.text())).toContain(
      '- # 旧版',
    );
  });

  it('回滚历史版本只确认一次，提交基准最新版本并抛出变更', async () => {
    const wrapper = await mountDrawer();
    buttonByText(wrapper, '版本历史')?.click();
    await flushPromises();

    const rows = wrapper.findAll('.version-row');
    buttonByText(wrapper, '回滚', need(rows[1], '历史版本行').element)?.click();
    expect(confirm).toHaveBeenCalledTimes(1);
    expect(api.aiSkillRollback).not.toHaveBeenCalled();

    const options = need(confirm.mock.calls[0], '确认调用')[0] as {
      onOk: () => Promise<void>;
    };
    await options.onOk();
    await flushPromises();

    expect(api.aiSkillRollback).toHaveBeenCalledWith('501', {
      baseVersionId: '702',
      targetVersionId: '701',
    });
    expect(message.success).toHaveBeenCalledWith('已回滚生成新版本 v3');
    expect(wrapper.emitted('changed')).toHaveLength(1);
    expect(api.aiSkillInfo).toHaveBeenCalledTimes(2);
  });

  it('删除历史版本只确认一次并刷新，成功后抛出变更', async () => {
    const wrapper = await mountDrawer();
    buttonByText(wrapper, '版本历史')?.click();
    await flushPromises();

    const rows = wrapper.findAll('.version-row');
    buttonByText(wrapper, '删除', need(rows[1], '历史版本行').element)?.click();
    expect(confirm).toHaveBeenCalledTimes(1);
    expect(api.aiSkillRemoveVersions).not.toHaveBeenCalled();

    const options = need(confirm.mock.calls[0], '确认调用')[0] as {
      onOk: () => Promise<void>;
    };
    await options.onOk();
    await flushPromises();

    expect(api.aiSkillRemoveVersions).toHaveBeenCalledWith(['701']);
    expect(message.success).toHaveBeenCalledWith('已删除历史版本 v1');
    expect(wrapper.emitted('changed')).toHaveLength(1);
  });

  it('概览展示最新版本的元数据依赖与参数化变量', async () => {
    api.aiSkillVersionDetail.mockImplementation((id: string) =>
      Promise.resolve(id === '702' ? { ...detailV2, metadata } : detailV1),
    );
    const wrapper = await mountDrawer();

    expect(wrapper.text()).toContain('元数据');
    expect(wrapper.text()).toContain('1.2.0');
    expect(wrapper.text()).toContain('合同');
    expect(wrapper.text()).toContain('合同审查');
    expect(wrapper.text()).toContain('business:query_contract');
    expect(wrapper.text()).toContain('document:document:upload');
    expect(wrapper.text()).toContain('9001');
    expect(wrapper.text()).toContain('user_name、current_date');
    expect(wrapper.text()).toContain('MCP 依赖仅作发布体检提示');
  });

  it('无元数据时展示空态提示', async () => {
    const wrapper = await mountDrawer();

    expect(wrapper.text()).toContain('该版本未声明结构化元数据');
  });

  it('依赖缺失时在概览与版本详情展示提示且不误报正常依赖', async () => {
    const dependency = {
      missingPermissions: ['document:removed'],
      missingTools: ['business:offline-tool'],
      unavailableMcpServers: [],
    };
    api.aiSkillVersionDetail.mockImplementation((id: string) =>
      Promise.resolve(
        id === '702' ? { ...detailV2, metadata, dependency } : detailV1,
      ),
    );
    const wrapper = await mountDrawer();

    expect(wrapper.text()).toContain('依赖缺失，技能可能无法正常工作');
    expect(wrapper.text()).toContain(
      '工具未注册或已下线：business:offline-tool',
    );
    expect(wrapper.text()).toContain('权限码未登记：document:removed');
    expect(wrapper.text()).not.toContain('MCP 服务不存在或未启用');

    buttonByText(wrapper, '版本历史')?.click();
    await flushPromises();
    const rows = wrapper.findAll('.version-row');
    buttonByText(
      wrapper,
      '查看正文',
      need(rows[0], '最新版本行').element,
    )?.click();
    await flushPromises();

    const detail = wrapper.find('.version-detail');
    expect(detail.text()).toContain('依赖缺失，技能可能无法正常工作');
    expect(detail.text()).toContain(
      '工具未注册或已下线：business:offline-tool',
    );
  });

  it('依赖全部可用时不展示缺失提示', async () => {
    api.aiSkillVersionDetail.mockImplementation((id: string) =>
      Promise.resolve(
        id === '702'
          ? {
              ...detailV2,
              dependency: {
                missingPermissions: [],
                missingTools: [],
                unavailableMcpServers: [],
              },
            }
          : detailV1,
      ),
    );
    const wrapper = await mountDrawer();

    expect(wrapper.text()).not.toContain('依赖缺失，技能可能无法正常工作');
  });

  it('引用影响面展示智能体状态、技能版本、归档提示并支持跳转', async () => {
    const wrapper = await mountDrawer();
    buttonByText(wrapper, '引用影响面')?.click();
    await flushPromises();

    expect(api.aiSkillReferences).toHaveBeenCalledWith('501');
    const rows = wrapper.findAll('.reference-row');
    expect(rows).toHaveLength(2);
    expect(need(rows[0], '草稿引用行').text()).toContain('草稿助手');
    expect(need(rows[0], '草稿引用行').text()).toContain('草稿');
    expect(need(rows[0], '草稿引用行').text()).toContain('智能体版本 v1');
    expect(need(rows[0], '草稿引用行').text()).toContain('绑定技能版本 v2');
    expect(need(rows[1], '归档引用行').text()).toContain('归档');
    expect(wrapper.text()).toContain('已归档引用仅作展示');

    buttonByText(
      wrapper,
      '前往智能体',
      need(rows[0], '草稿引用行').element,
    )?.click();
    await flushPromises();

    expect(router.push).toHaveBeenCalledWith({
      path: '/ai/agent',
      query: { agentId: '9', agentName: '草稿助手' },
    });
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });
});
