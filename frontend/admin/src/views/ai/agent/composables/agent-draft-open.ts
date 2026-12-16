import type { ID } from '@/api/common';

import type { Ref } from 'vue';

import type {
  AgentDraftForm,
  AgentDraftTranslate,
  AgentOptionsApi,
} from './agent-draft-context';

import { aiAgentInfo, aiAgentVersionInfo } from '@/api/ai/agent';

import { getDefaultValues, parseVisibleDomains } from './agent-draft-config';

export interface AgentDraftOpenDeps {
  agentVersionId: Ref<ID | undefined>;
  applyConfig: (
    json?: null | string,
    knowledgeIds?: ID[],
    mcpServerIds?: string[],
    subAgentIds?: ID[],
    skillVersionIds?: ID[],
  ) => void;
  assetVersion: Ref<number | undefined>;
  currentAgentId: Ref<ID | undefined>;
  draftVersion: Ref<number | undefined>;
  form: AgentDraftForm;
  isBuiltIn: Ref<boolean>;
  isUpdate: Ref<boolean>;
  loading: Ref<boolean>;
  options: AgentOptionsApi;
  /** 复位 Tab / 校验摘要等交互态，保持打开路径唯一入口 */
  resetWorkspace: () => void;
  t: AgentDraftTranslate;
  markPristine: () => void;
}

/** 打开弹窗：复位 → 加载选项 → 有 agentId 时按草稿/已发布快照回填 */
export function useAgentDraftOpen(deps: AgentDraftOpenDeps): {
  open: (
    agentId: ID | undefined,
    close: () => Promise<unknown>,
  ) => Promise<void>;
} {
  const {
    agentVersionId,
    applyConfig,
    assetVersion,
    currentAgentId,
    draftVersion,
    form,
    isBuiltIn,
    isUpdate,
    loading,
    options,
    resetWorkspace,
    markPristine,
  } = deps;

  async function open(
    agentId: ID | undefined,
    close: () => Promise<unknown>,
  ): Promise<void> {
    loading.value = true;
    resetWorkspace();
    currentAgentId.value = agentId;
    isBuiltIn.value = false;
    isUpdate.value = false;
    agentVersionId.value = undefined;
    draftVersion.value = undefined;
    assetVersion.value = undefined;
    // 先复位再加载：详情请求失败时绝不能把上一个实体的配置留在表单里
    Object.assign(form, getDefaultValues());
    try {
      await options.loadOptions();
      if (agentId) {
        isUpdate.value = true;
        const agent = await aiAgentInfo(agentId);
        isBuiltIn.value = agent?.isBuiltIn ?? false;
        assetVersion.value = agent?.version ?? undefined;
        Object.assign(form, {
          agentKey: agent?.agentKey ?? '',
          icon: agent?.icon ?? '',
          name: agent?.name ?? '',
          description: agent?.description ?? '',
          status: agent?.status ?? '0',
          visibleDomains: parseVisibleDomains(agent?.visibleDomains),
        });
        if (agent?.draftVersionId) {
          // 有草稿：直接编辑草稿（带草稿版本乐观锁）
          const draft = await aiAgentVersionInfo(agent.draftVersionId);
          agentVersionId.value = draft?.id;
          draftVersion.value = draft?.version ?? undefined;
          applyConfig(
            draft?.configJson,
            draft?.knowledgeIds,
            draft?.mcpServerIds,
            draft?.subAgentIds,
            draft?.skillVersionIds,
          );
          await options.resolveSkillBindings();
        } else if (agent?.publishedVersionId) {
          // 无草稿（首次发布后/内置资产）：以已发布快照为初始值，保存时由后端新建下一版草稿
          const published = await aiAgentVersionInfo(agent.publishedVersionId);
          applyConfig(
            published?.configJson,
            published?.knowledgeIds,
            published?.mcpServerIds,
            published?.subAgentIds,
            published?.skillVersionIds,
          );
          await options.resolveSkillBindings();
          // 快照里的版本号是发布时钉住的旧值；作为新草稿起点时清空，避免用户在不知情下钉住旧提示词
          form.promptVersion = null;
        }
      }
      markPristine();
    } catch (error) {
      // 详情加载失败：复位并关窗，避免停留在一张空白/过期的表单上被误保存
      console.error(error);
      Object.assign(form, getDefaultValues());
      isUpdate.value = false;
      markPristine();
      await close();
    } finally {
      loading.value = false;
    }
  }

  return { open };
}
