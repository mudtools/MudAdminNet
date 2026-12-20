import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import SkillEditModal from '../skill-edit-modal.vue';
import SkillUploadModal from '../skill-upload-modal.vue';

const api = vi.hoisted(() => ({
  aiSkillCreateVersion: vi.fn(),
  aiSkillUpload: vi.fn(),
  aiSkillVersionDetail: vi.fn(),
}));

const clipboard = vi.hoisted(() => ({ copy: vi.fn() }));

const message = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('@/api/ai/skill', () => api);
vi.mock('@vueuse/core', () => ({
  useClipboard: () => clipboard,
}));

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
    Alert: defineComponent({
      name: 'AntAlert',
      props: ['message', 'type'],
      setup: (props: any) => () =>
        h('div', { class: 'alert', 'data-type': props.type }, props.message),
    }),
    Button: defineComponent({
      name: 'AntButton',
      props: ['disabled', 'loading', 'size'],
      emits: ['click'],
      setup:
        (props: any, { emit, slots }: any) =>
        () =>
          h(
            'button',
            {
              disabled: props.disabled,
              onClick: () => emit('click'),
            },
            slots.default?.(),
          ),
    }),
    Input: Object.assign(
      defineComponent({
        name: 'AntInput',
        props: ['disabled', 'id', 'maxlength', 'placeholder', 'value'],
        emits: ['update:value'],
        setup(props: any, { emit }: any) {
          return () =>
            h('input', {
              disabled: props.disabled,
              id: props.id,
              maxlength: props.maxlength,
              placeholder: props.placeholder,
              value: props.value,
              onInput: (event: Event) =>
                emit('update:value', (event.target as HTMLInputElement).value),
            });
        },
      }),
      {
        TextArea: defineComponent({
          name: 'AntTextArea',
          props: [
            'disabled',
            'id',
            'maxlength',
            'placeholder',
            'rows',
            'value',
          ],
          emits: ['update:value'],
          setup(props: any, { emit }: any) {
            return () =>
              h('textarea', {
                disabled: props.disabled,
                id: props.id,
                maxlength: props.maxlength,
                placeholder: props.placeholder,
                value: props.value,
                onInput: (event: Event) =>
                  emit(
                    'update:value',
                    (event.target as HTMLTextAreaElement).value,
                  ),
              });
          },
        }),
      },
    ),
    InputNumber: defineComponent({
      name: 'AntInputNumber',
      props: ['disabled', 'max', 'min', 'value'],
      emits: ['update:value'],
      setup:
        (props: any, { emit }: any) =>
        () =>
          h('input', {
            disabled: props.disabled,
            type: 'number',
            value: props.value,
            onInput: (event: Event) =>
              emit(
                'update:value',
                Number((event.target as HTMLInputElement).value),
              ),
          }),
    }),
    Modal: defineComponent({
      name: 'AntModal',
      props: ['confirmLoading', 'okText', 'open', 'title', 'width'],
      emits: ['ok', 'update:open'],
      setup:
        (_: unknown, { emit, slots }: any) =>
        () =>
          h('div', { class: 'modal' }, [
            h('button', { class: 'modal-ok', onClick: () => emit('ok') }, 'ok'),
            slots.default?.(),
          ]),
    }),
    Spin: passthrough('AntSpin', ['spinning']),
    Tag: passthrough('AntTag', ['color']),
  };
});

const skill = {
  activeReferenceCount: 0,
  description: '旧描述',
  id: '501',
  latestVersionId: '701',
  latestVersionNo: 1,
  name: 'report-helper',
  resourceCount: 1,
  sha256: 'abcdef0123456789',
  sizeBytes: 2048,
  status: '0' as const,
  versionCount: 1,
};

const metadata = {
  boundTools: ['business:query_contract'],
  intents: ['进展总结'],
  mcpServerIds: [] as string[],
  priority: 10,
  requiredPermissions: ['document:document:upload'],
  tags: ['周报'],
  variables: ['user_name'],
  version: '1.0.0',
};

const detail = {
  activeReferenceCount: 0,
  content: '# 周报助手\n\n正文',
  description: '旧描述',
  id: '701',
  isLatest: true,
  metadata,
  remark: null,
  resourceDetails: [],
  sha256: 'abcdef0123456789',
  sizeBytes: 2048,
  skillId: '501',
  skillName: 'report-helper',
  source: 'Upload' as const,
  versionNo: 1,
};

beforeEach(() => {
  vi.clearAllMocks();
  Object.defineProperty(window, 'message', {
    configurable: true,
    value: message,
  });
  api.aiSkillVersionDetail.mockResolvedValue(detail);
  api.aiSkillCreateVersion.mockResolvedValue({
    ...detail,
    content: '更新正文',
    description: '新描述',
    id: '702',
    isLatest: true,
    versionNo: 2,
  });
  api.aiSkillUpload.mockResolvedValue({
    created: true,
    message: 'ok',
    name: 'report-helper',
    skillId: '501',
    versionId: '702',
    versionNo: 1,
  });
  clipboard.copy.mockResolvedValue(undefined);
});

function mountEdit() {
  return mount(SkillEditModal, {
    attachTo: document.body,
    props: { open: true, skill },
  });
}

async function setTextarea(
  wrapper: {
    find: (selector: string) => {
      setValue: (value: string) => Promise<void>;
    };
  },
  selector: string,
  value: string,
) {
  const textarea = wrapper.find(selector);
  await textarea.setValue(value);
}

describe('AI 技能在线编辑弹窗', () => {
  it('打开时加载最新版本、锁定名称并带版本提示与字数统计', async () => {
    const wrapper = mountEdit();
    await flushPromises();

    expect(api.aiSkillVersionDetail).toHaveBeenCalledWith('701');
    expect(wrapper.text()).toContain('report-helper');
    expect(wrapper.text()).toContain('名称即工具标识，不可修改');
    expect(wrapper.text()).toContain('保存后将生成 v2 新版本');
    expect(
      (wrapper.find('.edit-description').element as HTMLTextAreaElement).value,
    ).toBe('旧描述');
    expect(
      (wrapper.find('.edit-content').element as HTMLTextAreaElement).value,
    ).toBe('# 周报助手\n\n正文');
  });

  it('内容未变化时不提交并提示', async () => {
    const wrapper = mountEdit();
    await flushPromises();

    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillCreateVersion).not.toHaveBeenCalled();
    expect(message.warning).toHaveBeenCalledWith(
      '内容未发生变化，未生成新版本',
    );
  });

  it('描述必须单行且不能为空，校验失败不提交', async () => {
    const wrapper = mountEdit();
    await flushPromises();
    await setTextarea(wrapper, '.edit-description', '第一行\n第二行');
    await setTextarea(wrapper, '.edit-content', '新的正文');

    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillCreateVersion).not.toHaveBeenCalled();
    expect(message.warning).toHaveBeenCalledWith(
      '描述需保持单行，不能包含换行',
    );
  });

  it('回显最新版本的元数据并随保存提交，成功生成新版本并抛出 saved', async () => {
    const wrapper = mountEdit();
    await flushPromises();
    await setTextarea(wrapper, '.edit-description', '  新描述  ');
    await setTextarea(wrapper, '.edit-content', '# 更新正文');
    await setTextarea(wrapper, '.edit-remark', ' 补充模板 ');

    expect(
      (wrapper.find('#skill-edit-meta-version').element as HTMLInputElement)
        .value,
    ).toBe('1.0.0');
    expect(
      (wrapper.find('#skill-edit-meta-tags').element as HTMLInputElement).value,
    ).toBe('周报');

    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillCreateVersion).toHaveBeenCalledWith('501', {
      baseVersionId: '701',
      content: '# 更新正文',
      description: '新描述',
      metadata,
      remark: '补充模板',
    });
    expect(message.success).toHaveBeenCalledWith('已生成新版本 v2');
    expect(wrapper.emitted('saved')?.[0]?.[0]).toMatchObject({
      id: '702',
      versionNo: 2,
    });
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });

  it('仅修改元数据也应生成新版本，并清洗逗号分隔输入', async () => {
    const wrapper = mountEdit();
    await flushPromises();
    await wrapper.find('#skill-edit-meta-tags').setValue(' 周报 , 汇报,汇报 ');

    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillCreateVersion).toHaveBeenCalledWith(
      '501',
      expect.objectContaining({
        metadata: {
          ...metadata,
          tags: ['周报', '汇报'],
        },
      }),
    );
  });

  it('元数据超限与非法变量名在提交前拦截', async () => {
    const wrapper = mountEdit();
    await flushPromises();
    await wrapper
      .find('#skill-edit-meta-tags')
      .setValue(
        Array.from({ length: 11 }, (_, index) => `标签${index}`).join(','),
      );
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillCreateVersion).not.toHaveBeenCalled();
    expect(message.warning).toHaveBeenCalledWith('标签最多 10 项');

    await wrapper.find('#skill-edit-meta-tags').setValue('周报');
    await wrapper.find('#skill-edit-meta-variables').setValue('1bad');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillCreateVersion).not.toHaveBeenCalled();
    expect(message.warning).toHaveBeenCalledWith(
      '参数化变量名只能包含小写字母、数字与下划线，且以字母开头：1bad',
    );
  });

  it('未填写变更说明时不传 remark，失败时展示后端冲突原文', async () => {
    api.aiSkillCreateVersion.mockRejectedValueOnce(new Error('基础版本已过期'));
    const wrapper = mountEdit();
    await flushPromises();
    await setTextarea(wrapper, '.edit-content', '# 修改后');

    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillCreateVersion).toHaveBeenCalledWith(
      '501',
      expect.objectContaining({ remark: undefined }),
    );
    expect(wrapper.text()).toContain('基础版本已过期');
    expect(wrapper.emitted('saved')).toBeUndefined();
  });
});

function mountUpload() {
  return mount(SkillUploadModal, {
    attachTo: document.body,
    props: { open: true },
  });
}

async function chooseFile(wrapper: ReturnType<typeof mountUpload>, file: File) {
  const input = wrapper.find('input[type="file"]');
  Object.defineProperty(input.element, 'files', {
    configurable: true,
    value: [file],
  });
  await input.trigger('change');
}

describe('AI 技能上传引导弹窗', () => {
  it('展示格式要求清单、SKILL.md 示例并支持复制', async () => {
    const wrapper = mountUpload();
    await flushPromises();

    expect(wrapper.findAll('li')).toHaveLength(16);
    expect(wrapper.text()).toContain('ZIP 格式要求');
    expect(wrapper.text()).toContain('可选元数据字段');
    expect(wrapper.text()).toContain('bound_tools');
    expect(wrapper.text()).toContain('SKILL.md 示例');
    expect(wrapper.find('.upload-example').text()).toContain('report-helper');
    expect(wrapper.find('.upload-example').text()).toContain('bound_tools');

    const copyButton = wrapper
      .findAll('button')
      .find((button) => button.text() === '复制示例');
    if (!copyButton) {
      throw new Error('未找到复制示例按钮');
    }
    await copyButton.trigger('click');
    await flushPromises();

    expect(clipboard.copy).toHaveBeenCalledWith(
      expect.stringContaining('report-helper'),
    );
    expect(message.success).toHaveBeenCalledWith('已复制');
  });

  it('未选文件时阻止提交并提示', async () => {
    const wrapper = mountUpload();
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillUpload).not.toHaveBeenCalled();
    expect(message.warning).toHaveBeenCalledWith('请先选择技能 ZIP 文件');
  });

  it('仅支持 zip 且体积不超过 2 MB，超限在选文件时即拦截', async () => {
    const wrapper = mountUpload();
    await chooseFile(
      wrapper,
      new File(['x'], 'skill.txt', { type: 'text/plain' }),
    );
    expect(message.warning).toHaveBeenCalledWith('仅支持 .zip 文件');

    const huge = new File(['x'], 'huge.zip', { type: 'application/zip' });
    Object.defineProperty(huge, 'size', { value: 2 * 1024 * 1024 + 1 });
    await chooseFile(wrapper, huge);
    expect(message.warning).toHaveBeenCalledWith('ZIP 大小不能超过 2 MB');
    expect(api.aiSkillUpload).not.toHaveBeenCalled();
  });

  it('新建技能 v1 成功提示并抛出 uploaded', async () => {
    const wrapper = mountUpload();
    await chooseFile(
      wrapper,
      new File(['zip'], 'report.zip', { type: 'application/zip' }),
    );
    await setTextarea(wrapper, '.edit-remark', ' 初次导入 ');
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();

    expect(api.aiSkillUpload).toHaveBeenCalledWith(
      expect.any(File),
      ' 初次导入 ',
    );
    expect(message.success).toHaveBeenCalledWith('已创建新技能 v1');
    expect(wrapper.emitted('uploaded')?.[0]?.[0]).toMatchObject({
      created: true,
      versionNo: 1,
    });
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });

  it('同名不同内容提示新版本，幂等命中提示未重复创建', async () => {
    api.aiSkillUpload.mockResolvedValueOnce({
      created: true,
      message: 'ok',
      name: 'report-helper',
      skillId: '501',
      versionId: '702',
      versionNo: 2,
    });
    const wrapper = mountUpload();
    await chooseFile(
      wrapper,
      new File(['zip'], 'report.zip', { type: 'application/zip' }),
    );
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();
    expect(message.success).toHaveBeenLastCalledWith('已创建新版本 v2');

    api.aiSkillUpload.mockResolvedValueOnce({
      created: false,
      message: 'same',
      name: 'report-helper',
      skillId: '501',
      versionId: '702',
      versionNo: 2,
    });
    await chooseFile(
      wrapper,
      new File(['zip'], 'report.zip', { type: 'application/zip' }),
    );
    await wrapper.find('.modal-ok').trigger('click');
    await flushPromises();
    expect(message.success).toHaveBeenLastCalledWith(
      '内容与现有版本 v2 一致，未重复创建',
    );
  });
});
