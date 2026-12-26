import type {
  AiAgentDraftConfig,
  AiAgentDraftPayload,
} from '@/api/ai/agent/model';
import type { ID } from '@/api/common';
import type { FormInstance } from 'antdv-next';

import type { Ref } from 'vue';

import type {
  AgentDraftCallbacks,
  AgentDraftForm,
  AgentDraftSaveOptions,
  AgentDraftSaveOutcome,
} from './agent-draft-context';

import { nextTick } from 'vue';

import {
  aiAgentInfo,
  aiAgentSaveDraft,
  aiAgentUpdateDraft,
  aiAgentVersionInfo,
} from '@/api/ai/agent';
import { BusinessException } from '@mud/contracts/http';

export interface AgentDraftSaveDeps {
  agentVersionId: Ref<ID | undefined>;
  assetVersion: Ref<number | undefined>;
  buildConfig: () => AiAgentDraftConfig;
  callbacks: AgentDraftCallbacks;
  currentAgentId: Ref<ID | undefined>;
  draftVersion: Ref<number | undefined>;
  /** 乐观锁冲突摘要与滚动定位由调用方组合，保存层只负责抛出 */
  focusFirstError: (error: unknown) => void;
  form: AgentDraftForm;
  formBodyEl: Ref<HTMLElement | undefined>;
  formInstance: Ref<FormInstance | undefined>;
  isUpdate: Ref<boolean>;
  saving: Ref<boolean>;
  t: (key: string, args?: Record<string, unknown>) => string;
  markPristine: () => void;
  validationError: Ref<string>;
}

/** 保存动作：校验、payload 组装、乐观锁补拉、发布引导与失败提示 */
export function useAgentDraftSave(deps: AgentDraftSaveDeps): {
  confirm: () => Promise<void>;
  save: (options?: AgentDraftSaveOptions) => Promise<AgentDraftSaveOutcome>;
} {
  const {
    agentVersionId,
    assetVersion,
    buildConfig,
    callbacks,
    currentAgentId,
    draftVersion,
    focusFirstError,
    form,
    formBodyEl,
    formInstance,
    isUpdate,
    saving,
    t,
    markPristine,
    validationError,
  } = deps;

  /** 保存结果只带版本主键与版本号，资产/草稿乐观锁版本需重新拉取 */
  async function refreshLockState(agentId: ID) {
    const agent = await aiAgentInfo(agentId);
    assetVersion.value = agent?.version ?? undefined;
    if (agentVersionId.value) {
      const draft = await aiAgentVersionInfo(agentVersionId.value);
      draftVersion.value = draft?.version ?? undefined;
    }
  }

  /** 新增成功后的发布引导：草稿对助手端不可见，必须显式提示下一步 */
  function askPublishAfterCreate(agentId: ID) {
    window.modal.confirm({
      title: t('pages.ai.agent.publishAfterSaveTitle'),
      content: t('pages.ai.agent.publishAfterSaveContent'),
      okText: t('pages.ai.agent.publishNow'),
      cancelText: t('pages.ai.agent.publishLater'),
      onOk: () => callbacks.onPublish(agentId),
    });
  }

  async function save(
    options: AgentDraftSaveOptions = {},
  ): Promise<AgentDraftSaveOutcome> {
    const { close = true, publishGuide = true, validate = true } = options;
    validationError.value = '';
    const instance = formInstance.value;
    if (!instance && validate) {
      // 加载中表单尚未挂载，不能跳过校验直接提交默认值
      window.message.warning(t('pages.ai.agent.formNotReady'));
      return { conflict: false, created: false, ok: false };
    }
    if (instance && validate) {
      try {
        await instance.validate();
      } catch (error) {
        // 校验失败只切换 Tab，不再走保存分支（避免锁定按钮与重复提示）
        focusFirstError(error);
        return { conflict: false, created: false, ok: false };
      }
    }
    let createdAgentId: ID | undefined;
    try {
      saving.value = true;
      callbacks.lock(true);
      const base: AiAgentDraftPayload = {
        agentKey: form.agentKey.trim(),
        icon: form.icon.trim(),
        name: form.name.trim(),
        description: form.description.trim(),
        status: form.status,
        visibleDomains: form.visibleDomains.join(','),
        config: buildConfig(),
        knowledgeIds: form.knowledgeIds.length > 0 ? form.knowledgeIds : null,
      };
      if (isUpdate.value) {
        const agentId = currentAgentId.value;
        if (agentId === undefined) {
          throw new Error('Missing agent ID');
        }
        // 乐观锁版本缺失（如首次保存后继续编辑）时先补拉，避免无 CAS 提交被后端拒绝
        if (
          assetVersion.value === undefined ||
          (agentVersionId.value && draftVersion.value === undefined)
        ) {
          await refreshLockState(agentId);
        }
        const result = await aiAgentUpdateDraft({
          ...base,
          agentId,
          version: assetVersion.value,
          agentVersionId: agentVersionId.value,
          draftVersion: draftVersion.value,
        });
        // 回写草稿主键；版本号需下次保存前补拉，避免带着过期 CAS 提交
        agentVersionId.value = result?.agentVersionId;
        assetVersion.value = undefined;
        draftVersion.value = undefined;
      } else {
        const result = await aiAgentSaveDraft(base);
        isUpdate.value = true;
        agentVersionId.value = result?.agentVersionId;
        currentAgentId.value = result?.agentId;
        createdAgentId = result?.agentId;
      }
      callbacks.onReload();
      markPristine();
      if (close) {
        await callbacks.close();
      }
      if (createdAgentId && publishGuide) {
        askPublishAfterCreate(createdAgentId);
      }
      return {
        agentId: createdAgentId ?? currentAgentId.value,
        agentVersionId: agentVersionId.value,
        conflict: false,
        created: createdAgentId !== undefined,
        ok: true,
      };
    } catch (error) {
      // 失败提示由 @mud/core 的响应处理统一弹出，这里只负责复位按钮与弹窗状态；
      // 乐观锁冲突（601）额外给出明确引导：编辑内容保留，刷新后重试即可
      console.error(error);
      const conflict = error instanceof BusinessException && error.code === 601;
      if (conflict) {
        validationError.value = t('pages.ai.agent.saveConflictTip');
        void nextTick(() =>
          formBodyEl.value?.scrollIntoView({
            behavior: 'smooth',
            block: 'start',
          }),
        );
      }
      return { conflict, created: false, ok: false };
    } finally {
      saving.value = false;
      callbacks.lock(false);
    }
  }

  async function confirm(): Promise<void> {
    await save({ close: true, publishGuide: true, validate: true });
  }

  return { confirm, save };
}
