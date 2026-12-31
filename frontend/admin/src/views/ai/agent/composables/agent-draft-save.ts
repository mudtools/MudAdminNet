import type {
  AiAgentDraftConfig,
  AiAgentDraftPayload,
} from '@/api/ai/agent/model';
import type { ID } from '@/api/common';
import type { FormInstance } from 'antdv-next';

import type { ComputedRef, Ref } from 'vue';

import type {
  AgentDraftForm,
  AgentDraftSaveOptions,
  AgentDraftSaveOutcome,
} from './agent-draft-context';

import { nextTick } from 'vue';

import {
  aiAgentInfo,
  aiAgentSaveDraft,
  aiAgentUpdate,
  aiAgentUpdateDraft,
  aiAgentVersionInfo,
} from '@/api/ai/agent';
import { BusinessException } from '@mud/contracts/http';

export interface AgentDraftSaveDeps {
  agentVersionId: Ref<ID | undefined>;
  assetDirty: ComputedRef<boolean>;
  assetSnapshot: Ref<string>;
  assetVersion: Ref<number | undefined>;
  buildConfig: () => AiAgentDraftConfig;
  currentAgentId: Ref<ID | undefined>;
  draftVersion: Ref<number | undefined>;
  /** 乐观锁冲突摘要与滚动定位由调用方组合，保存层只负责抛出 */
  focusFirstError: (error: unknown) => void;
  form: AgentDraftForm;
  formBodyEl: Ref<HTMLElement | undefined>;
  formInstance: Ref<FormInstance | undefined>;
  isUpdate: Ref<boolean>;
  saving: Ref<boolean>;
  serializeAssetFields: () => string;
  t: (key: string, args?: Record<string, unknown>) => string;
  markPristine: (snapshot?: string) => void;
  validationError: Ref<string>;
}

/** 保存动作：校验、payload 组装、资产字段独立更新、乐观锁回写与冲突自愈 */
export function useAgentDraftSave(deps: AgentDraftSaveDeps): {
  save: (options?: AgentDraftSaveOptions) => Promise<AgentDraftSaveOutcome>;
} {
  const {
    agentVersionId,
    assetDirty,
    assetSnapshot,
    assetVersion,
    buildConfig,
    currentAgentId,
    draftVersion,
    focusFirstError,
    form,
    formBodyEl,
    formInstance,
    isUpdate,
    saving,
    serializeAssetFields,
    t,
    markPristine,
    validationError,
  } = deps;

  /** 请求队列：自动保存、手动保存、编排保存与发布前保存共用同一单飞通道 */
  let tail: Promise<unknown> = Promise.resolve();

  function save(
    options: AgentDraftSaveOptions = {},
  ): Promise<AgentDraftSaveOutcome> {
    const task = tail.then(() => runSave(options));
    tail = task.catch(() => undefined);
    return task;
  }

  /** 保存响应已回写版本号；冲突/兜底时按最新草稿或已发布快照对齐会话 */
  async function refreshLockState(agentId: ID) {
    const agent = await aiAgentInfo(agentId);
    assetVersion.value = agent?.version ?? undefined;
    if (agent?.draftVersionId) {
      agentVersionId.value = agent.draftVersionId;
      const draft = await aiAgentVersionInfo(agent.draftVersionId);
      draftVersion.value = draft?.version ?? undefined;
    } else {
      agentVersionId.value = undefined;
      draftVersion.value = undefined;
    }
  }

  async function runSave(
    options: AgentDraftSaveOptions = {},
  ): Promise<AgentDraftSaveOutcome> {
    const { validate = true } = options;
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
    // 提交快照先于请求固定：请求在途期间的编辑不随本次保存被并入基线
    const formSnapshot = JSON.stringify(form);
    const submittedAssetFields = serializeAssetFields();
    const config = buildConfig();
    let createdAgentId: ID | undefined;
    try {
      saving.value = true;
      if (isUpdate.value) {
        const agentId = currentAgentId.value;
        if (agentId === undefined) {
          throw new Error('Missing agent ID');
        }
        // 资产治理字段走独立资产更新与独立 CAS，仅相对加载基线确有变化时提交
        if (assetDirty.value) {
          await aiAgentUpdate({
            agentKey: form.agentKey.trim(),
            description: form.description.trim(),
            icon: form.icon.trim(),
            id: agentId,
            name: form.name.trim(),
            status: form.status,
            version: assetVersion.value,
            visibleDomains: form.visibleDomains.join(','),
          });
          const latest = await aiAgentInfo(agentId);
          assetVersion.value = latest?.version ?? undefined;
          // 资产字段已落库：即使随后草稿保存失败也不重复提交同一批资产变更
          assetSnapshot.value = submittedAssetFields;
        }
        // 草稿已存在时必须携带草稿版本参与强 CAS；缺失时先按最新草稿对齐再提交
        if (agentVersionId.value && draftVersion.value === undefined) {
          await refreshLockState(agentId);
        }
        const result = await aiAgentUpdateDraft({
          agentId,
          agentVersionId: agentVersionId.value,
          config,
          draftVersion: draftVersion.value,
          knowledgeIds: form.knowledgeIds.length > 0 ? form.knowledgeIds : null,
        });
        agentVersionId.value = result?.agentVersionId ?? agentVersionId.value;
        draftVersion.value = result?.draftVersion ?? draftVersion.value;
        if (result?.assetVersion !== undefined) {
          assetVersion.value = result.assetVersion;
        }
        assetSnapshot.value = submittedAssetFields;
      } else {
        const base: AiAgentDraftPayload = {
          agentKey: form.agentKey.trim(),
          icon: form.icon.trim(),
          name: form.name.trim(),
          description: form.description.trim(),
          status: form.status,
          visibleDomains: form.visibleDomains.join(','),
          config,
          knowledgeIds: form.knowledgeIds.length > 0 ? form.knowledgeIds : null,
        };
        const result = await aiAgentSaveDraft(base);
        isUpdate.value = true;
        currentAgentId.value = result?.agentId;
        agentVersionId.value = result?.agentVersionId;
        draftVersion.value = result?.draftVersion;
        assetVersion.value = result?.assetVersion ?? 1;
        assetSnapshot.value = submittedAssetFields;
        createdAgentId = result?.agentId;
      }
      markPristine(formSnapshot);
      return {
        agentId: createdAgentId ?? currentAgentId.value,
        agentVersionId: agentVersionId.value,
        conflict: false,
        created: createdAgentId !== undefined,
        draftVersion: draftVersion.value,
        ok: true,
      };
    } catch (error) {
      console.error(error);
      const conflict = error instanceof BusinessException && error.code === 601;
      if (conflict) {
        // 冲突自愈：刷新最新版本供用户手动重试，避免旧版本号持续触发 601
        const agentId = currentAgentId.value;
        if (agentId !== undefined && isUpdate.value) {
          try {
            await refreshLockState(agentId);
          } catch (refreshError) {
            console.error(refreshError);
          }
        }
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
    }
  }

  return { save };
}
