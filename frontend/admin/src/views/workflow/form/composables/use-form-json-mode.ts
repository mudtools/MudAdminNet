import type { FormRuleSchema } from '@mud/workflow/views/start';

import { ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import { normalizeFormRule, validateFormRule } from '@mud/workflow/views/start';
import { message } from 'antdv-next';

export interface FormJsonModeDeps {
  applySchema: (value: FormRuleSchema) => void;
  disabled: () => boolean;
  getSchema: () => FormRuleSchema;
}

/** JSON 高级模式：整树编辑，按存储契约归一化后再落库 */
export function useFormJsonMode(deps: FormJsonModeDeps) {
  const { t } = useI18n() as unknown as {
    t: (key: string, args?: Record<string, unknown>) => string;
  };

  const jsonOpen = ref(false);
  const jsonText = ref('');
  const jsonEditorMode: any = 'text';

  function openJson() {
    if (deps.disabled()) return;
    jsonText.value = JSON.stringify(deps.getSchema(), null, 2);
    jsonOpen.value = true;
  }

  function applyJson() {
    if (deps.disabled()) return;
    let parsed: FormRuleSchema;
    try {
      parsed = JSON.parse(jsonText.value);
    } catch {
      message.error(t('pages.workflow.form.json.invalid'));
      return;
    }
    const normalized = normalizeFormRule(parsed);
    const errors = validateFormRule(normalized);
    if (errors.length > 0) {
      message.error(errors[0]);
      return;
    }
    deps.applySchema(normalized);
    jsonOpen.value = false;
    message.success(t('pages.workflow.form.json.applied'));
  }

  return { applyJson, jsonEditorMode, jsonOpen, jsonText, openJson };
}
