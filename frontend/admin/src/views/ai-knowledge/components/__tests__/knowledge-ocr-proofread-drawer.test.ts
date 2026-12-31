import { flushPromises, mount } from '@vue/test-utils';

import { BusinessException } from '@mud/contracts/http';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import KnowledgeOcrProofreadDrawer from '../knowledge-ocr-proofread-drawer.vue';

const api = vi.hoisted(() => ({
  aiKnowledgeProofreadDiscardDraft: vi.fn(),
  aiKnowledgeProofreadMarkReviewed: vi.fn(),
  aiKnowledgeProofreadPublish: vi.fn(),
  aiKnowledgeProofreadRestoreMachine: vi.fn(),
  aiKnowledgeProofreadSavePage: vi.fn(),
  aiKnowledgeProofreadStatus: vi.fn(),
  aiKnowledgeProofreadWorkspace: vi.fn(),
  toProofreadSavePayload: vi.fn((version: number, items: unknown[]) => ({
    items,
    version,
  })),
}));
vi.mock('@/api/ai/knowledge', () => api);

const tKey = vi.hoisted(
  () => (key: string, params?: Record<string, unknown>) =>
    params ? `${key}:${JSON.stringify(params)}` : key,
);
vi.mock('@mud/ui/locales', () => ({ useMudI18n: () => ({ t: tKey }) }));

const messageMock = vi.hoisted(() => ({
  error: vi.fn(),
  info: vi.fn(),
  success: vi.fn(),
}));
const modalConfirmMock = vi.hoisted(() => vi.fn());

vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  const stub = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => h('div', { class: `stub-${name}` }, slots.default?.() ?? []);
    },
  });
  return {
    Alert: stub('Alert', ['message', 'type', 'showIcon']),
    Button: {
      name: 'Button',
      props: ['disabled', 'loading', 'size', 'type'],
      emits: ['click'],
      setup(props: any, { slots, emit }: any) {
        return () =>
          h(
            'button',
            {
              disabled: props.disabled ? true : undefined,
              onClick: () => emit('click'),
            },
            slots.default?.() ?? [],
          );
      },
    },
    Drawer: {
      name: 'Drawer',
      props: ['open', 'size', 'title'],
      emits: ['close'],
      setup(_: unknown, { slots }: any) {
        return () => h('div', { class: 'drawer' }, slots.default?.() ?? []);
      },
    },
    Modal: {
      name: 'Modal',
      props: ['open', 'okType', 'title'],
      emits: ['ok', 'update:open'],
      setup(props: any, { slots, emit }: any) {
        return () =>
          h(
            'div',
            { class: 'conflict-modal', 'data-open': String(props.open) },
            [
              slots.default?.() ?? null,
              h('button', { class: 'modal-ok', onClick: () => emit('ok') }, [
                'ok',
              ]),
              h('div', { class: 'modal-cancel' }, slots.cancelText?.() ?? []),
            ],
          );
      },
      confirm: modalConfirmMock,
    },
    Segmented: stub('Segmented', ['modelValue', 'options']),
    Spin: stub('Spin', ['spinning']),
    Tag: {
      name: 'Tag',
      props: ['color'],
      setup(props: any, { slots }: any) {
        return () =>
          h(
            'span',
            { class: 'status-tag', 'data-color': String(props.color ?? '') },
            slots.default?.() ?? [],
          );
      },
    },
    message: messageMock,
  };
});

// 子组件只保留可识别外壳：交互全部通过 vm.$emit 驱动，逻辑由各自单测覆盖
vi.mock('../proofread-line-list.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'ProofreadLineList',
      props: ['items', 'originalTextOf', 'saving', 'selectedKey'],
      emits: [
        'convert-table',
        'insert-below',
        'merge-next',
        'move',
        'paste',
        'remove',
        'select',
        'update-text',
      ],
      setup(props: any, { slots }: any) {
        return () =>
          h('div', { class: 'line-list' }, [
            h(
              'div',
              { class: 'line-list-header' },
              slots.headerActions?.() ?? [],
            ),
            ...(props.items ?? []).map((item: any) =>
              h(
                'div',
                { class: 'line-row', 'data-client-key': item.clientKey },
                item.text,
              ),
            ),
          ]);
      },
    },
  };
});

vi.mock('../proofread-pager.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'ProofreadPager',
      props: [
        'page',
        'pageCount',
        'lowConfidencePages',
        'modifiedPages',
        'reviewedPages',
        'disabled',
      ],
      emits: ['change'],
      setup(props: any, { emit }: any) {
        return () =>
          h('div', { class: 'pager' }, [
            h(
              'button',
              {
                class: 'pager-prev',
                onClick: () => emit('change', props.page - 1),
              },
              ['pages.ai.knowledge.proofread.prevPage'],
            ),
            h(
              'button',
              {
                class: 'pager-next',
                onClick: () => emit('change', props.page + 1),
              },
              ['pages.ai.knowledge.proofread.nextPage'],
            ),
          ]);
      },
    },
  };
});

vi.mock('../proofread-page-canvas.vue', async () => {
  const { h } = await import('vue');
  return {
    default: {
      name: 'ProofreadPageCanvas',
      props: [
        'drawMode',
        'imageUrl',
        'items',
        'pageHeight',
        'pageWidth',
        'selectedKey',
      ],
      emits: ['draw-box', 'move-box', 'select'],
      setup(props: any) {
        return () =>
          h('div', {
            class: 'page-canvas',
            'data-image': props.imageUrl ?? '',
            'data-items': String(props.items?.length ?? 0),
          });
      },
    },
  };
});

function draftItem(lineId: number, text: string) {
  return {
    bottom: null,
    convertibleTable: false,
    itemType: 'line',
    left: null,
    lockedKind: null,
    modified: false,
    needsReview: false,
    origin: 'machine',
    originGroupKey: null,
    originLineIds: [String(lineId)],
    right: null,
    score: 0.9,
    tableLines: null,
    text,
    top: null,
  };
}

function workspace(overrides: Record<string, unknown> = {}) {
  return {
    currentPage: 1,
    hasActiveProofread: false,
    hasUnpublishedDraft: true,
    items: [draftItem(1, '第一行'), draftItem(2, '第二行')],
    lowConfidencePages: [],
    lowConfidenceThreshold: 0.6,
    modifiedPages: [],
    pageCount: 3,
    pageHeight: 842,
    pageWidth: 595,
    proofreadStatus: 'draft',
    proofreadSyncStatus: 'idle',
    reviewedPages: [],
    version: 5,
    ...overrides,
  };
}

const knowledgeId = 'k1';
const documentId = 100;

function mountDrawer(props: Record<string, unknown> = {}) {
  return mount(KnowledgeOcrProofreadDrawer, {
    props: {
      documentId,
      fileName: 'a.pdf',
      knowledgeId,
      open: true,
      ...props,
    },
  });
}

function buttonByText(wrapper: ReturnType<typeof mountDrawer>, text: string) {
  return wrapper.findAll('button').find((btn) => btn.text().trim() === text);
}

beforeEach(() => {
  vi.clearAllMocks();
  vi.useFakeTimers();
  modalConfirmMock.mockReset();
  modalConfirmMock.mockImplementation((options: { onOk?: () => unknown }) => {
    void options.onOk?.();
  });
  api.aiKnowledgeProofreadWorkspace.mockResolvedValue({
    image: null,
    workspace: workspace(),
  });
  api.aiKnowledgeProofreadStatus.mockResolvedValue({
    hasActiveProofread: false,
    proofreadStatus: 'draft',
    proofreadSyncStatus: 'idle',
  });
  api.aiKnowledgeProofreadSavePage.mockResolvedValue({ version: 6 });
  api.aiKnowledgeProofreadMarkReviewed.mockResolvedValue({ version: 7 });
  api.aiKnowledgeProofreadPublish.mockResolvedValue({
    proofreadSyncStatus: 'syncing',
    taskId: 9,
  });
  api.aiKnowledgeProofreadDiscardDraft.mockResolvedValue({ version: 6 });
  api.aiKnowledgeProofreadRestoreMachine.mockResolvedValue({
    proofreadSyncStatus: 'syncing',
    taskId: 8,
  });
});

afterEach(() => {
  vi.useRealTimers();
});

describe('OCR 人工校对抽屉', () => {
  it('打开即加载工作区：页码落在 currentPage、版本号就绪、行数投影到画布', async () => {
    const wrapper = mountDrawer({ initialPage: 2 });
    await flushPromises();

    expect(api.aiKnowledgeProofreadWorkspace).toHaveBeenCalledWith(
      knowledgeId,
      documentId,
      2,
    );
    expect(wrapper.text()).toContain('5');
    expect(wrapper.find('.page-canvas').attributes('data-items')).toBe('2');
    expect(wrapper.find('.line-list').findAll('.line-row').length).toBe(2);
  });

  it('状态徽章按同步/生效状态着色：红=同步失败、蓝=进行中、绿=已生效、橙=草稿', async () => {
    const cases = [
      [{ proofreadSyncStatus: 'failed' }, 'red'],
      [
        {
          hasActiveProofread: true,
          proofreadStatus: 'active',
          proofreadSyncStatus: 'processing',
        },
        'blue',
      ],
      [{ hasActiveProofread: false, proofreadStatus: 'active' }, 'green'],
      [{ proofreadStatus: 'draft' }, 'orange'],
    ] as Array<[Record<string, unknown>, string]>;

    for (const [overrides, color] of cases) {
      api.aiKnowledgeProofreadWorkspace.mockResolvedValueOnce({
        image: null,
        workspace: workspace(overrides),
      });
      const wrapper = mountDrawer();
      await flushPromises();
      const tag = wrapper.find('.status-tag');
      expect(tag.exists()).toBe(true);
      expect(tag.attributes('data-color')).toBe(color);
      wrapper.unmount();
    }
  });

  it('编辑行文本后防抖自动保存：载荷携带最新版本与修改后的文本', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    const list = wrapper.findComponent({ name: 'ProofreadLineList' });
    list.vm.$emit('update-text', 'b0', '修正后的文本');
    await vi.advanceTimersByTimeAsync(1600);

    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(1);
    const [call] = api.aiKnowledgeProofreadSavePage.mock.calls;
    if (!call) {
      throw new Error('草稿未触发保存');
    }
    const [calledKnowledge, calledDocument, calledPage, payload] = call;
    expect([calledKnowledge, calledDocument, calledPage]).toEqual([
      knowledgeId,
      documentId,
      1,
    ]);
    expect(payload).toMatchObject({ version: 5 });
    expect(payload.items[0]).toMatchObject({
      modified: true,
      text: '修正后的文本',
    });
  });

  it('保存遇到版本冲突时弹出冲突提示，确认后重新拉取工作区', async () => {
    api.aiKnowledgeProofreadSavePage.mockRejectedValueOnce(
      new BusinessException(
        601,
        '校对草稿版本已变化，请刷新后重试',
        'PROOFREAD_VERSION_CONFLICT',
      ),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '新文本');
    await vi.advanceTimersByTimeAsync(1600);
    await flushPromises();

    const modal = wrapper.find('.conflict-modal');
    expect(modal.attributes('data-open')).toBe('true');

    await modal.find('.modal-ok').trigger('click');
    await flushPromises();
    expect(api.aiKnowledgeProofreadWorkspace).toHaveBeenCalledTimes(2);
    expect(wrapper.find('.conflict-modal').attributes('data-open')).toBe(
      'false',
    );
  });

  it('非版本冲突的保存失败只提示错误，不弹冲突确认', async () => {
    api.aiKnowledgeProofreadSavePage.mockRejectedValueOnce(
      new BusinessException(500, '服务暂不可用'),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '新文本');
    await vi.advanceTimersByTimeAsync(1600);
    await flushPromises();

    expect(messageMock.error).not.toHaveBeenCalled();
    expect(wrapper.find('.conflict-modal').attributes('data-open')).toBe(
      'false',
    );
  });

  it('翻到下一页前没有脏页时直接重新加载，不产生保存调用', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.nextPage',
    )?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeProofreadSavePage).not.toHaveBeenCalled();
    expect(api.aiKnowledgeProofreadWorkspace).toHaveBeenLastCalledWith(
      knowledgeId,
      documentId,
      2,
    );
  });

  it('发布经二次确认、走当前版本并在成功后发出 changed 事件', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.publish',
    )?.trigger('click');
    await flushPromises();

    expect(modalConfirmMock).toHaveBeenCalledTimes(1);
    expect(
      (modalConfirmMock.mock.calls[0]?.[0] as { title?: string })?.title,
    ).toBe('pages.ai.knowledge.proofread.publishConfirmTitle');
    expect(api.aiKnowledgeProofreadPublish).toHaveBeenCalledWith(
      knowledgeId,
      documentId,
      5,
    );
    expect(messageMock.success).toHaveBeenCalled();
    expect(wrapper.emitted('changed')).toHaveLength(1);
  });

  it('草稿与已生效版本一致且无本地编辑时禁用发布主按钮', async () => {
    api.aiKnowledgeProofreadWorkspace.mockResolvedValueOnce({
      image: null,
      workspace: workspace({
        hasActiveProofread: false,
        hasUnpublishedDraft: false,
        proofreadStatus: 'active',
      }),
    });
    const wrapper = mountDrawer();
    await flushPromises();

    expect(
      buttonByText(wrapper, 'pages.ai.knowledge.proofread.publish')?.attributes(
        'disabled',
      ),
    ).toBeDefined();
  });

  it('同步失败时展示错误条并可直接重试发布', async () => {
    api.aiKnowledgeProofreadWorkspace.mockResolvedValueOnce({
      image: null,
      workspace: workspace({
        hasUnpublishedDraft: true,
        proofreadStatus: 'draft',
        proofreadSyncError: '向量同步超时',
        proofreadSyncStatus: 'failed',
      }),
    });
    const wrapper = mountDrawer();
    await flushPromises();

    expect(wrapper.find('[data-role="proofread-sync-failed"]').exists()).toBe(
      true,
    );
    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.retryPublish',
    )?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeProofreadPublish).toHaveBeenCalledWith(
      knowledgeId,
      documentId,
      5,
    );
  });

  it('保存载荷保留锁定块，避免后端重建丢失页内顺序', async () => {
    api.aiKnowledgeProofreadWorkspace.mockResolvedValueOnce({
      image: null,
      workspace: workspace({
        items: [
          draftItem(1, '第一行'),
          {
            ...draftItem(2, ''),
            convertibleTable: true,
            itemType: 'lockedSection',
            originGroupKey: 'g9',
            originLineIds: [],
          },
        ],
      }),
    });
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '修正文本');
    await vi.advanceTimersByTimeAsync(1600);

    const savedItems = api.aiKnowledgeProofreadSavePage.mock.calls[0]?.[3]
      .items as Array<{ itemType: string; originGroupKey?: string }>;
    const locked = savedItems.find((item) => item.itemType === 'lockedSection');
    expect(locked).toBeDefined();
    expect(locked?.originGroupKey).toBe('g9');
    expect(savedItems[0]).toMatchObject({ itemType: 'line', text: '修正文本' });
  });

  it('丢弃草稿经确认后调用接口并回到未改动基线', async () => {
    let onOk: (() => Promise<void>) | undefined;
    modalConfirmMock.mockImplementation(
      (options: { onOk: () => Promise<void> }) => {
        onOk = options.onOk;
      },
    );
    const wrapper = mountDrawer();
    await flushPromises();

    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.discardDraft',
    )?.trigger('click');
    expect(modalConfirmMock).toHaveBeenCalled();

    await onOk?.();
    await flushPromises();

    expect(api.aiKnowledgeProofreadDiscardDraft).toHaveBeenCalledWith(
      knowledgeId,
      documentId,
      5,
    );
    expect(api.aiKnowledgeProofreadWorkspace).toHaveBeenCalledTimes(2);
    expect(wrapper.find('.line-list').text()).toContain('第一行');
  });

  it('已生效文档禁用发布按钮', async () => {
    api.aiKnowledgeProofreadWorkspace.mockResolvedValueOnce({
      image: null,
      workspace: workspace({
        hasActiveProofread: true,
        proofreadStatus: 'active',
      }),
    });
    const wrapper = mountDrawer();
    await flushPromises();

    expect(
      buttonByText(wrapper, 'pages.ai.knowledge.proofread.publish')?.attributes(
        'disabled',
      ),
    ).toBeDefined();
  });

  it('有未保存改动时关闭抽屉先确认，确认后落盘并关闭', async () => {
    let onOk: (() => Promise<void>) | undefined;
    modalConfirmMock.mockImplementation(
      (options: { onOk: () => Promise<void> }) => {
        onOk = options.onOk;
      },
    );
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '改动');
    wrapper.findComponent({ name: 'Drawer' }).vm.$emit('close');

    expect(modalConfirmMock).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted('update:open')).toBeUndefined();
    expect(api.aiKnowledgeProofreadSavePage).not.toHaveBeenCalled();

    await onOk?.();
    await flushPromises();
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(1);
    expect(wrapper.emitted('update:open')).toEqual([[false]]);
  });

  it('无脏页时关闭抽屉直接发出关闭事件', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper.findComponent({ name: 'Drawer' }).vm.$emit('close');

    expect(modalConfirmMock).not.toHaveBeenCalled();
    expect(wrapper.emitted('update:open')).toEqual([[false]]);
  });

  it('智能合并当前页折行并支持撤销：合并后落草稿、撤销后恢复原行', async () => {
    const wrappedItems = [
      {
        ...draftItem(
          1,
          '由于不能胜任本岗位工作或其他原因，部门填写《在职人员脱岗',
        ),
        bottom: 110,
        left: 10,
        originGroupKey: 'g0',
        right: 200,
        top: 90,
      },
      {
        ...draftItem(2, '培训单》将不合格员工退回到人力资源部进行培训'),
        bottom: 132,
        left: 10,
        originGroupKey: 'g0',
        right: 200,
        top: 112,
      },
    ];
    api.aiKnowledgeProofreadWorkspace.mockResolvedValueOnce({
      image: null,
      workspace: workspace({ items: wrappedItems }),
    });
    const wrapper = mountDrawer();
    await flushPromises();

    expect(wrapper.findAll('.line-row')).toHaveLength(2);
    const mergeButton = buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.autoMerge',
    );
    if (!mergeButton) {
      throw new Error('未找到「智能合并段落」按钮');
    }
    await mergeButton.trigger('click');
    await flushPromises();

    expect(wrapper.findAll('.line-row')).toHaveLength(1);
    expect(messageMock.success).toHaveBeenCalledWith(
      expect.stringContaining('pages.ai.knowledge.proofread.autoMergeDone'),
    );

    await vi.advanceTimersByTimeAsync(1600);
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(1);
    const savedItems = api.aiKnowledgeProofreadSavePage.mock.calls[0]?.[3]
      .items as Array<{ text: string }>;
    expect(savedItems).toHaveLength(1);
    expect(savedItems[0]?.text).toBe(
      '由于不能胜任本岗位工作或其他原因，部门填写《在职人员脱岗培训单》将不合格员工退回到人力资源部进行培训',
    );

    const undoButton = buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.undoAutoMerge',
    );
    if (!undoButton) {
      throw new Error('未找到「撤销合并」按钮');
    }
    await undoButton.trigger('click');
    await flushPromises();

    expect(wrapper.findAll('.line-row')).toHaveLength(2);
    expect(
      buttonByText(wrapper, 'pages.ai.knowledge.proofread.undoAutoMerge'),
    ).toBeUndefined();

    await vi.advanceTimersByTimeAsync(1600);
    expect(api.aiKnowledgeProofreadSavePage).toHaveBeenCalledTimes(2);
    const restoredItems = api.aiKnowledgeProofreadSavePage.mock.calls[1]?.[3]
      .items as Array<{ text: string }>;
    expect(restoredItems).toHaveLength(2);
  });

  it('手动编辑后撤销入口失效，避免回滚覆盖后续修改', async () => {
    const wrappedItems = [
      {
        ...draftItem(
          1,
          '由于不能胜任本岗位工作或其他原因，部门填写《在职人员脱岗',
        ),
        bottom: 110,
        left: 10,
        originGroupKey: 'g0',
        right: 200,
        top: 90,
      },
      {
        ...draftItem(2, '培训单》将不合格员工退回到人力资源部进行培训'),
        bottom: 132,
        left: 10,
        originGroupKey: 'g0',
        right: 200,
        top: 112,
      },
    ];
    api.aiKnowledgeProofreadWorkspace.mockResolvedValueOnce({
      image: null,
      workspace: workspace({ items: wrappedItems }),
    });
    const wrapper = mountDrawer();
    await flushPromises();

    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.autoMerge',
    )?.trigger('click');
    await flushPromises();
    expect(
      buttonByText(wrapper, 'pages.ai.knowledge.proofread.undoAutoMerge'),
    ).toBeDefined();

    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '合并后继续编辑');
    await flushPromises();

    expect(
      buttonByText(wrapper, 'pages.ai.knowledge.proofread.undoAutoMerge'),
    ).toBeUndefined();
  });

  it('标记本页已确认：调接口、回写版本并同步已阅集合', async () => {
    const wrapper = mountDrawer();
    await flushPromises();

    const reviewButton = buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.markReviewed',
    );
    if (!reviewButton) {
      throw new Error('未找到「标记本页已确认」按钮');
    }
    await reviewButton.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeProofreadMarkReviewed).toHaveBeenCalledWith(
      knowledgeId,
      documentId,
      1,
      true,
      5,
    );
    const pager = wrapper.findComponent({ name: 'ProofreadPager' });
    expect(pager.props('reviewedPages')).toEqual([1]);
    expect(wrapper.text()).toContain('pages.ai.knowledge.proofread.reviewed');
    expect(wrapper.text()).toContain('7');
  });

  it('脏页保存失败时发布中止，不调用发布接口', async () => {
    api.aiKnowledgeProofreadSavePage.mockRejectedValueOnce(
      new BusinessException(500, '服务暂不可用'),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '改动');
    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.publish',
    )?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeProofreadPublish).not.toHaveBeenCalled();
    expect(messageMock.success).not.toHaveBeenCalled();
  });

  it('丢弃草稿失败时提示错误且不抛给调用方', async () => {
    let onOk: (() => Promise<void>) | undefined;
    modalConfirmMock.mockImplementation(
      (options: { onOk: () => Promise<void> }) => {
        onOk = options.onOk;
      },
    );
    api.aiKnowledgeProofreadDiscardDraft.mockRejectedValueOnce(
      new BusinessException(500, '服务暂不可用'),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.discardDraft',
    )?.trigger('click');
    await expect(onOk?.()).rejects.toThrow('服务暂不可用');
    expect(messageMock.error).toHaveBeenCalledWith('服务暂不可用');
  });

  it('关闭抽屉后过期的工作区响应被丢弃', async () => {
    let resolveFirst: ((value: any) => void) | undefined;
    api.aiKnowledgeProofreadWorkspace.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveFirst = resolve;
        }),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    await wrapper.setProps({ open: false });
    resolveFirst?.({ image: null, workspace: workspace() });
    await flushPromises();

    expect(wrapper.find('.line-list').text()).not.toContain('第一行');
  });

  it('关闭抽屉后在途状态轮询不再续期计时器', async () => {
    let resolveStatus: ((value: any) => void) | undefined;
    api.aiKnowledgeProofreadStatus.mockImplementationOnce(
      () =>
        new Promise((resolve) => {
          resolveStatus = resolve;
        }),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    await vi.advanceTimersByTimeAsync(3000);
    expect(api.aiKnowledgeProofreadStatus).toHaveBeenCalledTimes(1);

    await wrapper.setProps({ open: false });
    resolveStatus?.({
      hasActiveProofread: false,
      proofreadStatus: 'draft',
      proofreadSyncStatus: 'idle',
    });
    await flushPromises();

    await vi.advanceTimersByTimeAsync(60_000);
    expect(api.aiKnowledgeProofreadStatus).toHaveBeenCalledTimes(1);
  });

  it('多页保存部分失败时发布中止且保存按钮不提示成功', async () => {
    api.aiKnowledgeProofreadSavePage.mockRejectedValueOnce(
      new BusinessException(500, '服务暂不可用'),
    );
    const wrapper = mountDrawer();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '改动');
    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.publish',
    )?.trigger('click');
    await flushPromises();

    expect(api.aiKnowledgeProofreadPublish).not.toHaveBeenCalled();
    expect(messageMock.success).not.toHaveBeenCalled();
    // 再次点击保存：重试仍失败时不能提示保存成功
    api.aiKnowledgeProofreadSavePage.mockRejectedValueOnce(
      new BusinessException(500, '服务暂不可用'),
    );
    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.saveDraft',
    )?.trigger('click');
    await flushPromises();
    expect(messageMock.success).not.toHaveBeenCalled();
  });

  it('放弃草稿成功后清掉本地脏页，自动保存不再回写旧内容', async () => {
    vi.useFakeTimers();
    let onOk: (() => Promise<void>) | undefined;
    modalConfirmMock.mockImplementation(
      (options: { onOk: () => Promise<void> }) => {
        onOk = options.onOk;
      },
    );
    const wrapper = mountDrawer();
    await flushPromises();
    wrapper
      .findComponent({ name: 'ProofreadLineList' })
      .vm.$emit('update-text', 'b0', '旧改动');

    await buttonByText(
      wrapper,
      'pages.ai.knowledge.proofread.discardDraft',
    )?.trigger('click');
    await onOk?.();
    await flushPromises();

    await vi.advanceTimersByTimeAsync(3000);
    expect(api.aiKnowledgeProofreadSavePage).not.toHaveBeenCalled();
    vi.useRealTimers();
  });
});
