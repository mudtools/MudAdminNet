/* eslint-disable vue/one-component-per-file -- 轻量组件替身集中定义，避免为测试拆出多个文件。 */

import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { flushPromises, mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import * as antdvNext from 'antdv-next';
import { createPinia } from 'pinia';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import DocumentShareModal from '../components/document-share-modal.vue';

// 真实 antdv 组件在并发门禁下挂载较慢，单独放宽当前文件的用例超时。
vi.setConfig({ testTimeout: 20_000 });

const mocks = vi.hoisted(() => ({
  buildShareUrl: vi.fn(),
  createShare: vi.fn(),
  resolveShareBaseUrl: vi.fn(),
  writeText: vi.fn(),
}));

const spies = vi.hoisted(() => ({
  error: vi.fn(),
  success: vi.fn(),
  warning: vi.fn(),
}));

vi.mock('@/api/document', () => ({
  documentApi: { documentShareCreate: mocks.createShare },
}));
vi.mock('@/config', () => ({
  resolveShareBaseUrl: mocks.resolveShareBaseUrl,
}));
vi.mock('@mud/documents/share', () => ({
  buildShareUrl: mocks.buildShareUrl,
}));

/** 轻量 Modal 外壳：平铺默认插槽与页脚，避免真实弹窗把内容传送到根节点外 */
vi.mock('antdv-next', async (importOriginal) => {
  const { defineComponent, h } = await import('vue');
  const actual = await importOriginal<typeof import('antdv-next')>();
  const ModalStub = defineComponent({
    name: 'ShareModalStub',
    props: {
      open: { default: false, type: Boolean },
    },
    setup(props, { slots }) {
      return () =>
        h('div', { 'data-modal-open': props.open }, [
          slots.default?.(),
          slots.footer?.(),
        ]);
    },
  });
  // 数字输入框在 jsdom 下不把原生 input 事件回写 v-model，这里用原生控件等价验证提交边界
  const InputNumberStub = defineComponent({
    name: 'InputNumber',
    props: {
      value: { default: null, type: Number },
    },
    emits: ['update:value'],
    setup(props, { emit }) {
      const notify = (event: Event) => {
        emit('update:value', Number((event.target as HTMLInputElement).value));
      };
      return () =>
        h('input', {
          onInput: notify,
          role: 'spinbutton',
          type: 'text',
          value: props.value ?? undefined,
        });
    },
  });
  return { ...actual, InputNumber: InputNumberStub, Modal: ModalStub };
});

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: {
    'zh-CN': {
      pages: {
        home: {
          document: {
            share: {
              close: '关闭',
              copyFailed: '复制失败',
              copyLink: '复制链接',
              create: '创建',
              created: '链接已创建',
              expireRange: '有效期须为 1-{max} 天',
            },
          },
        },
      },
    },
  },
});

const record: DocumentItem = {
  allowedActions: ['share'],
  categoryId: '1',
  code: 'DOC-1',
  contentType: 'application/pdf',
  createTime: '2026-01-01T00:00:00Z',
  favorite: false,
  fileSize: '1024',
  fileSuffix: 'pdf',
  id: '1',
  knowledgeImports: [],
  name: '示例.pdf',
  ownerId: '1',
  status: 'Published',
  tagIds: [],
  tags: [],
  updateTime: '2026-01-01T00:00:00Z',
  version: 1,
};

const policy: DocumentPolicy = {
  accessLogRetentionDays: 30,
  allowedExtensions: ['pdf'],
  batchDownloadMaxBytes: '104857600',
  batchOperationMaxCount: 50,
  maxUploadBytes: '104857600',
  recycleRetentionDays: 30,
  shareDefaultExpireDays: 7,
  shareMaxExpireDays: 365,
};

function normalizedText(element: { text(): string }) {
  return element.text().replace(/\s+/g, '');
}

async function mountModal(options?: {
  policy?: typeof policy;
  record?: null | typeof record;
}) {
  const wrapper = mount(DocumentShareModal, {
    props: {
      open: true,
      policy: options?.policy ?? policy,
      // null 表示显式不传文档记录，用于验证提交守卫
      record:
        options?.record === null ? undefined : (options?.record ?? record),
    },
    global: {
      plugins: [createPinia(), i18n],
    },
  });
  await flushPromises();
  return wrapper;
}

function findButton(
  wrapper: ReturnType<typeof mountModal> extends Promise<infer T> ? T : never,
  text: string,
) {
  const button = wrapper
    .findAll('button')
    .find((element) => normalizedText(element).includes(text));
  if (!button) throw new Error(`未找到按钮：${text}`);
  return button;
}

beforeEach(() => {
  vi.clearAllMocks();
  mocks.buildShareUrl.mockReturnValue('https://share.example/SC-1');
  mocks.createShare.mockResolvedValue({ shareCode: 'SC-1' });
  mocks.resolveShareBaseUrl.mockReturnValue('https://share.example');
  vi.spyOn(antdvNext.message, 'error').mockImplementation(spies.error);
  vi.spyOn(antdvNext.message, 'success').mockImplementation(spies.success);
  vi.spyOn(antdvNext.message, 'warning').mockImplementation(spies.warning);
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe('业务端文档分享弹窗', () => {
  it('按策略默认天数创建分享链接', async () => {
    const wrapper = await mountModal();

    await findButton(wrapper, '创建').trigger('click');
    await flushPromises();

    expect(mocks.createShare).toHaveBeenCalledWith(
      expect.objectContaining({
        documentId: '1',
        expireDays: 7,
        maxVisit: null,
        password: null,
      }),
    );
    expect(mocks.buildShareUrl).toHaveBeenCalledWith(
      'https://share.example',
      'SC-1',
    );
    expect(spies.success).toHaveBeenCalled();
  });

  it('超过最大有效天数时提示且不创建链接', async () => {
    const wrapper = await mountModal();

    const expireInput = wrapper.findAll('input[role="spinbutton"]')[0];
    if (!expireInput) throw new Error('未找到有效天数输入框');
    await expireInput.setValue('366');
    await findButton(wrapper, '创建').trigger('click');
    await flushPromises();

    expect(spies.warning).toHaveBeenCalledWith(expect.any(String));
    expect(mocks.createShare).not.toHaveBeenCalled();
  });

  it('低于最小有效天数时提示且不创建链接', async () => {
    const wrapper = await mountModal();

    const expireInput = wrapper.findAll('input[role="spinbutton"]')[0];
    if (!expireInput) throw new Error('未找到有效天数输入框');
    await expireInput.setValue('0');
    await findButton(wrapper, '创建').trigger('click');
    await flushPromises();

    expect(spies.warning).toHaveBeenCalledWith(expect.any(String));
    expect(mocks.createShare).not.toHaveBeenCalled();
  });

  it('缺少文档记录时提交不调用创建接口', async () => {
    const wrapper = await mountModal({ record: null });

    await findButton(wrapper, '创建').trigger('click');
    await flushPromises();

    expect(mocks.createShare).not.toHaveBeenCalled();
  });

  it('剪贴板写入失败时提示复制失败', async () => {
    mocks.writeText.mockRejectedValue(new Error('剪贴板不可用'));
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText: mocks.writeText },
    });
    const wrapper = await mountModal();

    await findButton(wrapper, '创建').trigger('click');
    await flushPromises();
    expect(mocks.createShare).toHaveBeenCalledTimes(1);

    await findButton(wrapper, '复制链接').trigger('click');
    await flushPromises();

    expect(spies.error).toHaveBeenCalledWith(expect.any(String));
    expect(mocks.writeText).toHaveBeenCalledWith('https://share.example/SC-1');
  });
});
