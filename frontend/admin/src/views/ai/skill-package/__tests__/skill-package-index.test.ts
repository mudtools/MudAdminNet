import type { AiSkillPackage } from '@/api/ai/skill-package/model';

import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SkillPackagePage from '../index.vue';

const api = vi.hoisted(() => ({
  aiSkillPackageDownloadUrl: vi.fn(),
  aiSkillPackageInfo: vi.fn(),
  aiSkillPackageList: vi.fn(),
  aiSkillPackageReferences: vi.fn(),
  aiSkillPackageRemove: vi.fn(),
  aiSkillPackageSetStatus: vi.fn(),
  aiSkillPackageUpload: vi.fn(),
  aiSkillPackageVersions: vi.fn(),
}));

const download = vi.hoisted(() => ({ downloadByUrl: vi.fn() }));

/** 搜索表单当前值、上传文件体积与激活的弹窗：用例内修改后触发对应交互 */
const state = vi.hoisted(() => ({
  fileSize: 10,
  keyword: '',
  params: undefined as undefined | { beginTime?: string; endTime?: string },
  status: '' as string,
}));

vi.mock('@/api/ai/skill-package', () => api);

vi.mock('@/utils/file/download', () => download);

vi.mock('@/components/vxe-table', () => ({
  resolveQueryFormValues: (_ref: unknown, values: unknown) => values ?? {},
  useTableQuery: () => ({ query: vi.fn(), reload: vi.fn(), reset: vi.fn() }),
  withDefaultVxeGridOptions: (options: unknown) => options,
}));

vi.mock('vxe-table', async () => {
  const { VxeGridStub } =
    await import('../../../document/__tests__/vxe-grid-stub');
  return { VxeGrid: VxeGridStub };
});

vi.mock('@/components', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Page: defineComponent({
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('main', slots.default?.()),
    }),
  };
});

vi.mock('../skill-package-search.vue', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    default: defineComponent({
      name: 'SkillPackageSearch',
      emits: ['reset', 'submit'],
      setup(_: unknown, { emit, expose, slots }: any) {
        expose({
          getValues: () => ({
            keyword: state.keyword,
            params: state.params,
            status: state.status,
          }),
          resetFields: () => undefined,
        });
        return () =>
          h('div', { class: 'search-form' }, [
            slots.toolbar?.(),
            h(
              'button',
              {
                class: 'search-submit',
                onClick: () =>
                  emit('submit', {
                    keyword: state.keyword,
                    params: state.params,
                    status: state.status,
                  }),
              },
              '搜索',
            ),
          ]);
      },
    }),
  };
});

vi.mock('@antdv-next/x-markdown', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    XMarkdown: defineComponent({
      name: 'XMarkdown',
      props: ['content'],
      setup: (props: any) => () =>
        h('div', { class: 'markdown' }, props.content),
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
          h('div', { class: name.toLowerCase() }, slots.default?.()),
    });

  /** Modal / Drawer：仅在 open 时渲染，并提供确定 / 取消按钮触发回调 */
  const overlay = (name: string) =>
    defineComponent({
      name,
      props: ['confirmLoading', 'open', 'title', 'width'],
      emits: ['cancel', 'ok', 'update:open'],
      setup(props: any, { emit, slots }: any) {
        return () => {
          if (!props.open) {
            return null;
          }
          return h('div', { class: `${name.toLowerCase()} overlay` }, [
            slots.default?.(),
            h(
              'button',
              { class: 'overlay-ok', onClick: () => emit('ok') },
              '确定',
            ),
            h(
              'button',
              { class: 'overlay-cancel', onClick: () => emit('cancel') },
              '取消',
            ),
          ]);
        };
      },
    });

  const TextArea = defineComponent({
    name: 'AntTextArea',
    props: ['maxlength', 'placeholder', 'rows', 'value'],
    emits: ['update:value'],
    setup(props: any, { emit }: any) {
      return () =>
        h('textarea', {
          class: 'change-note',
          maxlength: props.maxlength,
          placeholder: props.placeholder,
          onInput: (event: Event) =>
            emit('update:value', (event.target as HTMLTextAreaElement).value),
        });
    },
  });

  return {
    Button: defineComponent({
      name: 'AntButton',
      props: ['danger', 'disabled', 'icon', 'loading', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { emit, slots }: any) {
        return () =>
          h(
            'button',
            { disabled: props.disabled, onClick: () => emit('click') },
            slots.default?.(),
          );
      },
    }),
    Card: defineComponent({
      name: 'AntCard',
      props: ['size', 'styles'],
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', { class: 'card' }, slots.default?.()),
    }),
    Drawer: overlay('AntDrawer'),
    Empty: defineComponent({
      name: 'AntEmpty',
      props: ['description'],
      setup: (props: any) => () =>
        h('div', { class: 'empty' }, props.description),
    }),
    Input: { TextArea },
    Modal: overlay('AntModal'),
    Popconfirm: passthrough('AntPopconfirm', ['placement', 'title']),
    Segmented: defineComponent({
      name: 'AntSegmented',
      props: ['options', 'value'],
      emits: ['change', 'update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            { class: 'segmented' },
            (props.options ?? []).map((option: any) =>
              h(
                'button',
                {
                  'data-mode': option.value,
                  onClick: () => {
                    emit('update:value', option.value);
                    emit('change', option.value);
                  },
                },
                option.label,
              ),
            ),
          );
      },
    }),
    Space: passthrough('AntSpace'),
    Spin: passthrough('AntSpin', ['delay', 'size', 'spinning', 'styles']),
    Tag: defineComponent({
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
    }),
    Upload: defineComponent({
      name: 'AntUpload',
      props: ['accept', 'beforeUpload', 'showUploadList'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'button',
            {
              class: 'upload-trigger',
              onClick: () =>
                props.beforeUpload?.(
                  new File(
                    [new Uint8Array(Math.max(0, state.fileSize))],
                    'skill.zip',
                  ),
                ),
            },
            slots.default?.(),
          );
      },
    }),
  };
});

const row: AiSkillPackage = {
  createTime: '2026-01-01 00:00:00',
  description: '报表技能包',
  id: '7001',
  name: '报表助手技能',
  resources: ['SKILL.md', 'templates/report.md'],
  sha256: 'a'.repeat(64),
  sizeBytes: 2048,
  status: '0',
  updateTime: '2026-01-02 00:00:00',
  version: 3,
  versionCount: 2,
};

function mountPage() {
  return mount(SkillPackagePage, {
    global: {
      directives: { access: {} },
      stubs: {
        'action-button': {
          props: ['danger', 'disabled', 'icon'],
          setup(
            props: { danger?: boolean; disabled?: boolean; icon?: unknown },
            { slots }: any,
          ) {
            return () =>
              h(
                'button',
                { class: 'action-button', disabled: props.disabled },
                slots.default?.(),
              );
          },
        },
      },
    },
  });
}

function findButton(wrapper: ReturnType<typeof mountPage>, text: string) {
  return wrapper.findAll('button').find((node) => node.text().trim() === text);
}

beforeEach(() => {
  vi.clearAllMocks();
  state.fileSize = 10;
  state.keyword = '';
  state.params = undefined;
  state.status = '';
  api.aiSkillPackageList.mockResolvedValue({ rows: [row], total: 1 });
  api.aiSkillPackageInfo.mockResolvedValue({
    ...row,
    content: '# 报表助手\n正文',
    resourceDetails: [{ bytes: 12, path: 'templates/report.md' }],
  });
  api.aiSkillPackageVersions.mockResolvedValue([
    {
      createTime: '2026-01-02 00:00:00',
      id: '7001',
      isLatest: true,
      sha256: 'a'.repeat(64),
      sizeBytes: 2048,
      status: '0',
      version: 3,
    },
  ]);
  api.aiSkillPackageSetStatus.mockResolvedValue(undefined);
  api.aiSkillPackageRemove.mockResolvedValue(undefined);
  api.aiSkillPackageDownloadUrl.mockResolvedValue('/upload/ai-skill/a.zip');
  api.aiSkillPackageUpload.mockResolvedValue({
    created: true,
    id: '7002',
    message: '',
    name: '报表助手技能',
    version: 4,
  });
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
  });
  Object.defineProperty(window, 'modal', {
    configurable: true,
    value: { confirm: vi.fn(), error: vi.fn() },
  });
});

describe('AI 技能包列表', () => {
  it('默认卡片视图加载清单并渲染状态与资源数', async () => {
    const wrapper = mountPage();
    await flushPromises();

    expect(api.aiSkillPackageList).toHaveBeenCalledTimes(1);
    expect(wrapper.text()).toContain('报表助手技能');
    expect(wrapper.text()).toContain('已启用');
    // 批量启停依赖表格勾选，卡片视图不出现
    expect(wrapper.text()).not.toContain('批量启用');
  });

  it('切换到表格视图后渲染表格与批量入口（未选中时禁用）', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('[data-mode="table"]').trigger('click');
    await flushPromises();

    expect(wrapper.find('.grid-toolbar').exists()).toBe(true);
    expect(wrapper.text()).toContain('批量启用');
    expect(
      findButton(wrapper, '批量启用')?.attributes('disabled'),
    ).toBeDefined();
  });

  it('关键字筛选按名称查询并携带真分页参数', async () => {
    const wrapper = mountPage();
    await flushPromises();

    state.keyword = 'report';
    await wrapper.find('.search-submit').trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageList).toHaveBeenLastCalledWith(
      expect.objectContaining({
        name: 'report',
        pageNum: 1,
        pageSize: 10,
      }),
    );
  });

  it('时间区间随 params 传给后端（半开区间由后端解释）', async () => {
    const wrapper = mountPage();
    await flushPromises();

    state.params = { beginTime: '2026-01-01', endTime: '2026-02-01' };
    await wrapper.find('.search-submit').trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageList).toHaveBeenLastCalledWith(
      expect.objectContaining({
        params: { beginTime: '2026-01-01', endTime: '2026-02-01' },
      }),
    );
  });

  it('卡片操作区启停后按目标状态调用并刷新清单', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const toggle = wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '禁用');
    expect(toggle).toBeDefined();
    await toggle?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageSetStatus).toHaveBeenCalledWith({
      ids: ['7001'],
      status: '1',
      scope: 'package',
    });
    expect(api.aiSkillPackageList).toHaveBeenCalledTimes(2);
  });

  it('启停失败时不抛出未处理异常且不刷新清单', async () => {
    api.aiSkillPackageSetStatus.mockRejectedValueOnce(
      new Error('技能包已被引用'),
    );
    const wrapper = mountPage();
    await flushPromises();
    const listCalls = api.aiSkillPackageList.mock.calls.length;

    const toggle = wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '禁用');
    await toggle?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageSetStatus).toHaveBeenCalledTimes(1);
    // 失败由运行时统一提示，页面 handleSetStatus 已 catch，不应继续刷新或抛出 rejection
    expect(api.aiSkillPackageList).toHaveBeenCalledTimes(listCalls);
  });

  it('详情打开时拉取完整信息并展示指纹与资源', async () => {
    const wrapper = mountPage();
    await flushPromises();

    const detail = wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '详情');
    await detail?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageInfo).toHaveBeenCalledWith('7001');
    expect(wrapper.find('.antmodal.overlay').exists()).toBe(true);
    expect(wrapper.text()).toContain(row.sha256);
    expect(wrapper.text()).toContain('2.0 KB');
  });

  it('详情内可打开版本历史并加载该技能的全部版本', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '详情')
      ?.trigger('click');
    await flushPromises();

    await findButton(wrapper, '版本历史')?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageVersions).toHaveBeenCalledWith('7001');
    expect(wrapper.find('.antdrawer.overlay').exists()).toBe(true);
    expect(wrapper.text()).toContain('v3');
  });

  it('详情内下载先取 presigned URL 再触发浏览器下载', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '详情')
      ?.trigger('click');
    await flushPromises();

    await findButton(wrapper, '下载')?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageDownloadUrl).toHaveBeenCalledWith('7001');
    expect(download.downloadByUrl).toHaveBeenCalledWith(
      expect.objectContaining({
        fileName: '报表助手技能-v3.zip',
        url: '/upload/ai-skill/a.zip',
      }),
    );
  });

  it('上传前做体积预检：空文件与超限给出可读错误且不打开确认框', async () => {
    const wrapper = mountPage();
    await flushPromises();

    state.fileSize = 0;
    await wrapper.find('.upload-trigger').trigger('click');
    expect(window.message.error).toHaveBeenCalledWith('技能包文件不能为空');
    expect(api.aiSkillPackageUpload).not.toHaveBeenCalled();
    expect(wrapper.find('.antmodal.overlay').exists()).toBe(false);

    state.fileSize = 3 * 1024 * 1024;
    await wrapper.find('.upload-trigger').trigger('click');
    expect(window.message.error).toHaveBeenCalledWith('技能包大小不能超过 2MB');
    expect(api.aiSkillPackageUpload).not.toHaveBeenCalled();
    expect(wrapper.find('.antmodal.overlay').exists()).toBe(false);
  });

  it('合法文件先弹确认框，确认后上传并按新建版本提示', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.upload-trigger').trigger('click');
    await flushPromises();
    expect(wrapper.find('.antmodal.overlay').exists()).toBe(true);

    const note = wrapper.find('.change-note');
    await note.setValue('补充模板');
    await wrapper.find('.overlay-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageUpload).toHaveBeenCalledWith(
      expect.any(File),
      '补充模板',
    );
    expect(window.message.success).toHaveBeenCalledWith('已创建新版本 v4');
    expect(api.aiSkillPackageList).toHaveBeenCalledTimes(2);
  });

  it('幂等命中（created=false）使用「内容一致」文案', async () => {
    api.aiSkillPackageUpload.mockResolvedValue({
      created: false,
      id: '7001',
      message: '',
      name: '报表助手技能',
      version: 3,
    });
    const wrapper = mountPage();
    await flushPromises();

    await wrapper.find('.upload-trigger').trigger('click');
    await flushPromises();
    await wrapper.find('.overlay-ok').trigger('click');
    await flushPromises();

    expect(window.message.success).toHaveBeenCalledWith(
      '内容与现有版本 v3 一致，未重复创建',
    );
  });

  it('版本抽屉启停传 scope=version 只作用于单版本', async () => {
    const wrapper = mountPage();
    await flushPromises();

    await wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '详情')
      ?.trigger('click');
    await flushPromises();
    await findButton(wrapper, '版本历史')?.trigger('click');
    await flushPromises();

    const drawer = wrapper.find('.antdrawer.overlay');
    const toggle = drawer
      .findAll('button')
      .find((node) => node.text().trim() === '禁用');
    expect(toggle).toBeDefined();
    await toggle?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageSetStatus).toHaveBeenCalledWith({
      ids: ['7001'],
      status: '1',
      scope: 'version',
    });
  });

  it('详情内可打开引用影响面并加载引用列表', async () => {
    api.aiSkillPackageReferences.mockResolvedValue([
      { agentId: '9', agentName: '客服助手', status: '1', versionNo: 1 },
    ]);
    const wrapper = mountPage();
    await flushPromises();

    await wrapper
      .findAll('.action-button')
      .find((node) => node.text().trim() === '详情')
      ?.trigger('click');
    await flushPromises();
    const referenceButton = wrapper
      .findAll('button')
      .find((node) => node.text().includes('引用'));
    expect(referenceButton).toBeDefined();
    await referenceButton?.trigger('click');
    await flushPromises();

    expect(api.aiSkillPackageReferences).toHaveBeenCalledWith('7001');
    expect(wrapper.text()).toContain('客服助手');
  });
});
