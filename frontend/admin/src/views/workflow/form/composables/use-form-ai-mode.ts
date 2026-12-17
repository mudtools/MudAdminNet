import type { FormRuleSchema } from '@mud/workflow/views/start';

import { ref } from 'vue';

import { flowFormAiSchema } from '@/api/workflow/form';
import { useI18n } from '@mud/ui/locales';
import { stringifyFormRule } from '@mud/workflow/views/start';
import { message } from 'antdv-next';

export interface FormAiModeDeps {
  disabled: () => boolean;
  /** AI 接口的表单 id；工作台复用场景可为空，按当前画布增量生成 */
  formId: string | undefined;
  getSchema: () => FormRuleSchema;
  /** 生成结果交给 JSON 模式复核后再入库 */
  onGenerated: (schema: FormRuleSchema) => void;
}

/** AI 生成：以当前画布为增量基线，产物先落到 JSON 复核弹窗 */
export function useFormAiMode(deps: FormAiModeDeps) {
  const { t } = useI18n() as unknown as {
    t: (key: string, args?: Record<string, unknown>) => string;
  };

  const aiOpen = ref(false);
  const aiPrompt = ref('');
  const aiLoading = ref(false);

  function openAi() {
    if (deps.disabled()) return;
    aiPrompt.value = '';
    aiOpen.value = true;
  }

  async function generateByAi() {
    if (deps.disabled()) return;
    const prompt = aiPrompt.value.trim();
    if (prompt.length < 5) {
      message.warning(t('pages.workflow.form.ai.promptMin'));
      return;
    }
    if (prompt.length > 2000) {
      message.warning(t('pages.workflow.form.ai.promptMax'));
      return;
    }
    aiLoading.value = true;
    try {
      const current = deps.getSchema();
      const result = await flowFormAiSchema(deps.formId, {
        prompt,
        // 当前画布内容作为增量基线，避免覆盖尚未保存的调整
        existingSchema: current.rule?.length
          ? stringifyFormRule(current)
          : undefined,
      });
      if (!result.success || !result.schema) {
        message.error(result.message || t('pages.workflow.form.ai.noSchema'));
        return;
      }
      let parsed: FormRuleSchema;
      try {
        parsed = JSON.parse(result.schema);
      } catch {
        message.error(t('pages.workflow.form.ai.invalidJson'));
        return;
      }
      aiOpen.value = false;
      deps.onGenerated(parsed);
      message.success(
        result.modelKey
          ? t('pages.workflow.form.ai.generatedWithModel', {
              model: result.modelKey,
            })
          : t('pages.workflow.form.ai.generated'),
      );
    } catch (error) {
      message.error(
        error instanceof Error
          ? error.message
          : t('pages.workflow.form.ai.failed'),
      );
    } finally {
      aiLoading.value = false;
    }
  }

  return { aiLoading, aiOpen, aiPrompt, generateByAi, openAi };
}
