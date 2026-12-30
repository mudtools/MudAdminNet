import type { DefJson } from '@/api/workflow/designer/model';
import type { FlowIssue } from '@mud/workflow/core';

import { computed, ref } from 'vue';

import { saveDesignerJson } from '@/api/workflow/designer';
import { createEmptyDocument, serializeDocument } from '@mud/workflow/core';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import { useFlowDocument } from '../use-flow-document';
import { useFlowPersistence } from '../use-flow-persistence';

vi.mock('@/api/workflow/designer', () => ({
  saveDesignerJson: vi.fn(),
}));

interface SetupOptions {
  blockingWarning?: FlowIssue;
  disabled?: boolean;
  errorIssues?: FlowIssue[];
  originalDef?: DefJson | null;
}

function setup(options: SetupOptions = {}) {
  const flow = useFlowDocument();
  const document = flow.document;
  const activeTab = ref<'basic' | 'flow' | 'form' | 'release'>('basic');
  const deps = {
    activeDraftKey: ref('draft-key'),
    activeTab,
    blockingWarning: computed(() => options.blockingWarning),
    blockingWarnings: computed<FlowIssue[]>(() =>
      options.blockingWarning?.blocking ? [options.blockingWarning] : [],
    ),
    canEditForm: computed(() => true),
    clearDraftKey: vi.fn(),
    clearRestoredDraft: vi.fn(),
    currentId: computed(() => 'def-1'),
    desktopPanel: ref<null | { validate?: () => Promise<boolean> }>(null),
    descriptorGuideOpen: ref(false),
    disabled: computed(() => options.disabled ?? false),
    document,
    emit: vi.fn(),
    errorIssues: computed<FlowIssue[]>(() => options.errorIssues ?? []),
    fieldCatalogLoading: ref(false),
    formDesignTab: ref<null | { validate: () => string[] }>(null),
    formSchemaBaseline: ref(''),
    isDesktop: ref(true),
    loading: ref(false),
    markPersistedSnapshot: vi.fn(),
    markSaved: flow.markSaved,
    mobilePanel: ref<null | { validate?: () => Promise<boolean> }>(null),
    notify: vi.fn(),
    originalDef: ref<DefJson | null>(options.originalDef ?? null),
    panelOpen: ref(false),
    problemOpen: ref(false),
    releasePanel: ref<null | { autoValidate: () => void }>(null),
    t: (key: string, args?: Record<string, unknown>) =>
      args ? `${key}:${JSON.stringify(args)}` : key,
  };
  const persistence = useFlowPersistence(deps);
  return { deps, document, flow, persistence };
}

function seedDocument(name = '请假') {
  const document = createEmptyDocument();
  document.id = 'def-1';
  document.flowName = name;
  document.designRevision = '3';
  return document;
}

describe('流程持久化载荷与保存', () => {
  beforeEach(() => {
    vi.mocked(saveDesignerJson).mockReset();
  });

  it('无表单 / 业务描述符 / 在线表单三种模式构建 form 载荷', () => {
    const { document, persistence } = setup();

    expect(persistence.buildFormPayload()).toEqual({ mode: 'none' });

    document.value.formBinding = { kind: 'BUSINESS', route: 'leave' };
    document.value.startExt = {
      BusinessFormDescriptor: JSON.stringify({ fields: [{ code: 'day' }] }),
    };
    const business = persistence.buildFormPayload();
    expect(business.mode).toBe('business');
    expect(business.route).toBe('leave');
    expect(business.descriptor?.fields).toHaveLength(1);

    document.value.formBinding = {
      kind: 'ONLINE',
      formId: '',
      formVersionId: '',
    };
    const online = persistence.buildFormPayload();
    expect(online.mode).toBe('online');
    expect(online.schema).toBeTruthy();
    expect(online.formId).toBeUndefined();
  });

  it('已绑定在线表单载荷只回传精确引用，不携带 schema（WP2）', () => {
    const { document, persistence } = setup();
    document.value.formBinding = {
      kind: 'ONLINE',
      formId: 'form-1',
      formVersionId: 'ver-1',
    };
    document.value.formDesign = {
      formId: 'form-1',
      formVersionId: 'ver-1',
      version: 1,
      status: 0,
      formContentHash: 'hash-1',
      schema: '{"schemaVersion":1,"engine":"form-create","rule":[]}',
    };

    const payload = persistence.buildFormPayload();
    expect(payload.formId).toBe('form-1');
    expect(payload.formVersionId).toBe('ver-1');
    expect(payload.expectedFormContentHash).toBe('hash-1');
    expect(payload.schema).toBeUndefined();
  });

  it('designer 载荷携带 expectedRevision 与合并后的定义', () => {
    const seeded = seedDocument();
    const { document, persistence } = setup({
      originalDef: serializeDocument(seeded),
    });
    document.value = seeded;
    const payload = persistence.buildDesignerPayload();
    expect(payload.expectedRevision).toBe('3');
    expect(payload.definition.flowName).toBe('请假');
    expect(payload.definition.nodeList.length).toBeGreaterThan(0);
  });

  it('渲染期序列化失败降级为 null 且带原因', async () => {
    const { document, persistence } = setup();
    document.value = seedDocument();
    // 不完整的在线绑定会让 serializeDocument 抛 FlowParseError
    document.value.formBinding = {
      kind: 'ONLINE',
      formId: 'form-1',
      formVersionId: '',
    };
    await Promise.resolve();
    expect(persistence.payloadError.value).toContain('表单绑定');
    expect(persistence.designerPayload.value).toBeNull();
  });

  it('保存成功：应用 revision、清草稿与恢复提示并转发 saved', async () => {
    const { deps, document, persistence } = setup();
    document.value = seedDocument();
    deps.originalDef.value = serializeDocument(document.value);
    vi.mocked(saveDesignerJson).mockResolvedValue({
      definitionId: 'def-1',
      formBinding: null,
      revision: '4',
      savedAt: '',
    });

    await expect(persistence.handleSave()).resolves.toBe(true);
    expect(document.value.designRevision).toBe('4');
    expect(deps.clearDraftKey).toHaveBeenCalledWith('draft-key');
    expect(deps.clearRestoredDraft).toHaveBeenCalled();
    expect(deps.emit).toHaveBeenCalledWith('saved', { id: 'def-1' });
    expect(persistence.saveError.value).toBe('');
  });

  it('保存进行中重复触发保存只发起一次请求', async () => {
    const { deps, document, persistence } = setup();
    document.value = seedDocument();
    deps.originalDef.value = serializeDocument(document.value);
    let resolveSave!: (value: unknown) => void;
    vi.mocked(saveDesignerJson).mockReturnValue(
      new Promise((resolve) => {
        resolveSave = resolve;
      }) as never,
    );

    const first = persistence.handleSave();
    await expect(persistence.handleSave()).resolves.toBe(false);
    resolveSave({
      definitionId: 'def-1',
      formBinding: null,
      revision: '4',
      savedAt: '',
    });
    await expect(first).resolves.toBe(true);
    expect(vi.mocked(saveDesignerJson)).toHaveBeenCalledTimes(1);
  });

  it('保存失败保留错误且不清除草稿', async () => {
    const { deps, document, persistence } = setup();
    document.value = seedDocument();
    deps.originalDef.value = serializeDocument(document.value);
    vi.mocked(saveDesignerJson).mockRejectedValue(new Error('revision 过期'));

    await expect(persistence.handleSave()).resolves.toBe(false);
    expect(persistence.saveError.value).toBe('revision 过期');
    expect(deps.clearDraftKey).not.toHaveBeenCalled();
    expect(deps.emit).not.toHaveBeenCalled();
  });

  it('校验失败定位到问题页签/面板/引导卡，不发起保存', async () => {
    const seeded = seedDocument();
    const original = serializeDocument(seeded);

    const formInvalid = setup({ originalDef: original });
    formInvalid.document.value = seeded;
    formInvalid.deps.formDesignTab.value = {
      validate: () => ['表单编码必填'],
    };
    await formInvalid.persistence.handleSave();
    expect(formInvalid.deps.activeTab.value).toBe('form');
    expect(formInvalid.deps.notify).toHaveBeenCalledWith('表单编码必填');
    expect(vi.mocked(saveDesignerJson)).not.toHaveBeenCalled();

    const issueInvalid = setup({
      errorIssues: [{ level: 'error', message: '节点缺失', stepId: 'n1' }],
      originalDef: original,
    });
    issueInvalid.document.value = seeded;
    await issueInvalid.persistence.handleSave();
    expect(issueInvalid.deps.problemOpen.value).toBe(true);
    expect(vi.mocked(saveDesignerJson)).not.toHaveBeenCalled();

    const warningBlocked = setup({
      blockingWarning: { level: 'warning', message: '缺描述符' },
      originalDef: original,
    });
    warningBlocked.document.value = seeded;
    await warningBlocked.persistence.handleSave();
    expect(warningBlocked.deps.descriptorGuideOpen.value).toBe(true);
    expect(vi.mocked(saveDesignerJson)).not.toHaveBeenCalled();
  });

  it('发布：脏则先保存，再切发布页签并触发面板预检', async () => {
    const { deps, document, persistence } = setup();
    document.value = seedDocument();
    deps.originalDef.value = serializeDocument(document.value);
    deps.releasePanel.value = { autoValidate: vi.fn() };
    vi.mocked(saveDesignerJson).mockResolvedValue({
      definitionId: 'def-1',
      formBinding: null,
      revision: '5',
      savedAt: '',
    });

    await persistence.handlePublish(true);
    expect(vi.mocked(saveDesignerJson)).toHaveBeenCalledTimes(1);
    expect(deps.activeTab.value).toBe('release');
    expect(deps.releasePanel.value?.autoValidate).toHaveBeenCalledTimes(1);

    await persistence.handlePublish(false);
    expect(vi.mocked(saveDesignerJson)).toHaveBeenCalledTimes(1);
  });

  it('禁用时发布直接返回', async () => {
    const { deps, persistence } = setup({ disabled: true });
    await persistence.handlePublish(false);
    expect(deps.activeTab.value).toBe('basic');
  });
});
