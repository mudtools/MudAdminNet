import { createApp, ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import { ACCEPT_TYPES, useAiAttachments } from '../use-ai-attachments';

const mocks = vi.hoisted(() => ({
  add: vi.fn(),
  confirm: vi.fn(),
  grantConsent: vi.fn(),
  preview: vi.fn(),
  remember: vi.fn(),
  toast: vi.fn(),
}));

vi.mock('@/adapters/mobile-ui', () => ({
  Dialog: { confirm: mocks.confirm },
  showImagePreview: mocks.preview,
  showToast: mocks.toast,
}));

type Attachments = ReturnType<typeof useAiAttachments>;

function makeState() {
  return {
    add: mocks.add,
    clear: vi.fn(),
    items: ref<{ error?: string; name: string; uid: string }[]>([]),
    ready: ref([]),
    remove: vi.fn(),
    retry: vi.fn(),
    toRequestAttachments: vi.fn(() => []),
    uploading: ref(false),
  };
}

let app: ReturnType<typeof createApp> | undefined;

function mount(
  run: (flow: Attachments) => void,
  state = makeState(),
  online = true,
) {
  let flow!: Attachments;
  const root = document.createElement('div');
  document.body.append(root);
  const config = ref({
    attachmentConsented: false,
    attachmentRequireConsent: true,
  });
  app = createApp({
    setup() {
      flow = useAiAttachments(
        state as never,
        { remember: mocks.remember, urlOf: () => undefined } as never,
        { grantConsent: mocks.grantConsent } as never,
        {
          network: { online },
          runtimeConfig: {
            config: config as never,
            maxFiles: ref(5),
            supportsVision: ref(false),
          },
        },
      );
      run(flow);
    },
    render: () => null,
  });
  app.mount(root);
  return { get: () => flow, config, state };
}

afterEach(() => {
  app?.unmount();
  app = undefined;
  document.body.replaceChildren();
});

describe('useAiAttachments', () => {
  it('附件类型白名单与原实现一致', () => {
    expect(ACCEPT_TYPES).toBe(
      'image/png,image/jpeg,image/webp,image/gif,.txt,.md,.csv,.json,.log,.docx,.xlsx,.pdf',
    );
  });

  it('当前模型不支持图片时拦下并提示', async () => {
    const { get } = mount((flow) => {
      void flow.handleFilesPicked([
        new File(['x'], 'a.png', { type: 'image/png' }),
      ]);
    });
    await vi.waitFor(() =>
      expect(mocks.toast).toHaveBeenCalledWith(
        '当前模型不支持图片输入，请改传文档',
      ),
    );
    expect(mocks.add).not.toHaveBeenCalled();
    expect(get().ready.value).toHaveLength(0);
  });

  it('文档附件按数量上限加入待发送区', async () => {
    mocks.add.mockResolvedValueOnce(true);
    mount((flow) => {
      void flow.handleFilesPicked([
        new File(['x'], 'a.txt', { type: 'text/plain' }),
      ]);
    });
    await vi.waitFor(() =>
      expect(mocks.add).toHaveBeenCalledWith(expect.any(File), 5),
    );
  });

  it('添加失败时提示最后一个条目的错误', async () => {
    mocks.add.mockResolvedValueOnce(false);
    const state = makeState();
    state.items.value = [{ error: '超过大小限制', name: 'big.zip', uid: 'u1' }];
    mount((flow) => {
      void flow.handleFilesPicked([new File(['x'], 'big.zip')]);
    }, state);
    await vi.waitFor(() =>
      expect(mocks.toast).toHaveBeenCalledWith('超过大小限制'),
    );
  });

  it('离线选择文件直接拦截', async () => {
    mount(
      (flow) => {
        void flow.handleFilesPicked([new File(['x'], 'a.txt')]);
      },
      makeState(),
      false,
    );
    await vi.waitFor(() =>
      expect(mocks.toast).toHaveBeenCalledWith({
        message: '网络已断开，请恢复连接后重试',
        type: 'fail',
      }),
    );
    expect(mocks.add).not.toHaveBeenCalled();
  });

  it('首次带附件发送前需同意并回写配置', async () => {
    mocks.confirm.mockResolvedValueOnce(undefined);
    const { get, config } = mount((flow) => {
      void flow.ensureAttachmentConsent();
    });
    await vi.waitFor(() => expect(mocks.grantConsent).toHaveBeenCalled());
    expect(config.value.attachmentConsented).toBe(true);
    expect(get().attachmentItems.value).toEqual([]);
  });

  it('取消同意则不授权', async () => {
    mocks.confirm.mockRejectedValueOnce(new Error('取消'));
    mount((flow) => {
      void flow.ensureAttachmentConsent();
    });
    await vi.waitFor(() => expect(mocks.confirm).toHaveBeenCalled());
    expect(mocks.grantConsent).not.toHaveBeenCalled();
  });

  it('发送成功后缓存本次附件地址', () => {
    const state = makeState();
    state.items.value = [{ name: 'a.png', uid: 'u1' }];
    const { get } = mount(() => undefined, state);
    get().rememberSent();
    expect(mocks.remember).toHaveBeenCalledWith(state.items.value);
  });
});
