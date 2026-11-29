import type { Ref } from 'vue';

import type { FormRuleSchema } from '@mud/workflow/views/start';

import { nextTick, ref, watch } from 'vue';

import {
  normalizeFormRule,
  stringifyFormRule,
  toDesignerRule,
  validateFormRule,
} from '@mud/workflow/views/start';

/** 受控编辑器只依赖 form-create 设计器暴露的最小实例契约。 */
export interface FormDesignerInstance {
  disabled?: (value: boolean) => void;
  getOption?: () => Record<string, any>;
  getRule?: () => any[];
  setOption?: (value: Record<string, any>) => void;
  setRule?: (value: any[]) => void;
}

interface FormSchemaEditorOptions {
  designer: Ref<FormDesignerInstance | undefined>;
  disabled: Ref<boolean>;
  modelValue: Ref<FormRuleSchema>;
  onUpdate: (schema: FormRuleSchema) => void;
  onValidation: (errors: string[]) => void;
}

function sameSchema(left: FormRuleSchema, right: FormRuleSchema) {
  return stringifyFormRule(left) === stringifyFormRule(right);
}

/**
 * 表单设计器状态机：父层 Schema 为真源，实例未挂载时缓存最近一次回填值。
 * 实例就绪后统一写入，避免异步组件吞掉首次 setRule。
 */
export function useFormSchemaEditor(options: FormSchemaEditorOptions) {
  const schema = ref(normalizeFormRule(options.modelValue.value));
  const ready = ref(false);
  let syncingDesigner = false;

  function writeToDesigner(value: FormRuleSchema) {
    const designer = options.designer.value;
    if (!designer) {
      return;
    }
    syncingDesigner = true;
    try {
      // 存储契约 → 设计器：必填规则还原为设计器的 $required 开关
      designer.setRule?.(toDesignerRule(value).rule ?? []);
      designer.setOption?.(value.option ?? {});
      designer.disabled?.(options.disabled.value);
      ready.value = true;
    } finally {
      syncingDesigner = false;
    }
  }

  watch(
    options.designer,
    async (designer) => {
      if (!designer) {
        ready.value = false;
        return;
      }
      await nextTick();
      // 等待期间实例可能已替换，过期回调不得覆盖新实例或最新 Schema。
      if (options.designer.value !== designer) {
        return;
      }
      writeToDesigner(schema.value);
    },
    { immediate: true },
  );

  watch(
    options.modelValue,
    (value) => {
      const next = normalizeFormRule(value);
      if (sameSchema(schema.value, next)) {
        return;
      }
      schema.value = next;
      writeToDesigner(next);
    },
    { deep: true },
  );

  watch(options.disabled, (disabled) => {
    options.designer.value?.disabled?.(disabled);
  });

  /** 读取设计器产物并归一化；首次回填完成前只读父层/缓存 Schema。 */
  function getSchema(): FormRuleSchema {
    const designer = options.designer.value;
    const next = normalizeFormRule({
      ...schema.value,
      rule:
        ready.value && designer?.getRule
          ? designer.getRule()
          : schema.value.rule,
      option:
        ready.value && designer?.getOption
          ? designer.getOption()
          : schema.value.option,
    });
    schema.value = next;
    return next;
  }

  /** 编程式回填，同时通知受控父层更新真源。 */
  function applySchema(value: FormRuleSchema) {
    const next = normalizeFormRule(value);
    schema.value = next;
    writeToDesigner(next);
    options.onUpdate(next);
  }

  /** 校验当前画布（未就绪时校验缓存 Schema），并通过 validation 事件发布。 */
  function validate(): string[] {
    const errors = validateFormRule(getSchema());
    options.onValidation(errors);
    return errors;
  }

  /** 用户编辑才回写父层；回填引发的 change 不制造脏状态。 */
  function handleChange() {
    if (syncingDesigner) {
      return;
    }
    options.onUpdate(getSchema());
  }

  return { applySchema, getSchema, handleChange, validate };
}
