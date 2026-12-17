/** 包装解析/序列化：schemaVersion/engine/engineVersion/rule/option 的唯一入口。 */

import type { FormRuleSchema, ParseFormRuleOptions } from './types.js';

import { DEFAULT_ENGINE_VERSION, ENGINE, SCHEMA_VERSION } from './manifest.js';

const DEFAULT_EMPTY_MESSAGE = '该流程尚未配置可填写的表单内容。';

/** 空表单包装（新建表单时使用）。 */
export function emptyFormRule(
  engineVersion: string = DEFAULT_ENGINE_VERSION,
): FormRuleSchema {
  return {
    schemaVersion: SCHEMA_VERSION,
    engine: ENGINE,
    engineVersion,
    rule: [],
    option: {},
  };
}

/**
 * 解析后端存储的包装 JSON；非法时抛出带中文文案的错误。
 * 空内容策略由调用方通过 options.empty 显式区分（PC 空包装 / APP 抛错）。
 */
export function parseFormRule(
  content?: null | string,
  options: ParseFormRuleOptions = {},
): FormRuleSchema {
  const blank = !content || content.trim().length === 0;
  if (blank) {
    if (options.empty === 'throw') {
      throw new Error(options.emptyMessage ?? DEFAULT_EMPTY_MESSAGE);
    }
    return emptyFormRule();
  }
  let parsed: any;
  try {
    parsed = JSON.parse(content);
  } catch {
    throw new Error('表单内容不是合法 JSON');
  }
  if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
    throw new Error('表单内容必须是 JSON 对象');
  }
  if (parsed.schemaVersion !== SCHEMA_VERSION) {
    throw new Error(`表单内容 schemaVersion 必须为 ${SCHEMA_VERSION}`);
  }
  if (parsed.engine !== ENGINE) {
    throw new Error(`表单内容 engine 必须为 ${ENGINE}`);
  }
  if (!Array.isArray(parsed.rule)) {
    throw new Error('表单内容缺少 rule 数组');
  }
  if (
    parsed.engineVersion !== undefined &&
    typeof parsed.engineVersion !== 'string'
  ) {
    throw new Error('表单内容 engineVersion 必须是字符串');
  }
  if (
    parsed.option !== undefined &&
    (!parsed.option ||
      typeof parsed.option !== 'object' ||
      Array.isArray(parsed.option))
  ) {
    throw new Error('表单内容 option 必须是对象');
  }
  return {
    schemaVersion: parsed.schemaVersion,
    engine: parsed.engine,
    engineVersion: parsed.engineVersion ?? DEFAULT_ENGINE_VERSION,
    rule: parsed.rule,
    option: parsed.option ?? {},
  };
}

/** 序列化包装 JSON（设计器保存 / JSON 模式）。 */
export function stringifyFormRule(schema: FormRuleSchema): string {
  return JSON.stringify({
    schemaVersion: SCHEMA_VERSION,
    engine: ENGINE,
    engineVersion: schema.engineVersion || DEFAULT_ENGINE_VERSION,
    rule: schema.rule ?? [],
    option: schema.option ?? {},
  });
}
