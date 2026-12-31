import type {
  AiOrchestrationCompileIssue,
  AiOrchestrationCompileResult,
  AiWorkflowDsl,
} from '@mud/contracts/ai';

import type { AgentDraftTranslate } from './agent-draft-context';

import { ref } from 'vue';

import { aiOrchestrationCompile } from '@/api/ai/orchestration';

/** 编排编译状态：问题清单、错误与在途请求序号，会话切换时整体复位并丢弃旧响应 */
export function useWorkflowCompile(
  ensureWorkflow: () => AiWorkflowDsl,
  t: AgentDraftTranslate,
) {
  const compiling = ref(false);
  const compileError = ref('');
  const issues = ref<AiOrchestrationCompileIssue[]>([]);
  const lastResult = ref<AiOrchestrationCompileResult | null>(null);
  let requestSequence = 0;

  function reset() {
    requestSequence += 1;
    compiling.value = false;
    compileError.value = '';
    issues.value = [];
    lastResult.value = null;
  }

  async function compile() {
    const dsl = ensureWorkflow();
    const requestId = ++requestSequence;
    compiling.value = true;
    compileError.value = '';
    issues.value = [];
    lastResult.value = null;
    try {
      const result = await aiOrchestrationCompile(dsl);
      if (requestId !== requestSequence) {
        return;
      }
      lastResult.value = result;
      issues.value = result?.issues ?? [];
      if (!result?.success) {
        window.message.warning(
          t('pages.ai.agent.compileFailedCount', {
            count: issues.value.length,
          }),
        );
      }
    } catch (error) {
      console.error(error);
      if (requestId !== requestSequence) {
        return;
      }
      compileError.value = t('pages.ai.agent.compileError');
    } finally {
      if (requestId === requestSequence) {
        compiling.value = false;
      }
    }
  }

  return {
    compile,
    compileError,
    compiling,
    issues,
    lastResult,
    resetCompileState: reset,
  };
}
