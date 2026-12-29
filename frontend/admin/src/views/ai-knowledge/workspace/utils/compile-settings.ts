import type { AiKnowledgeCompileSettingsVo } from '@/api/ai/knowledge/model';

/** 编译开关三态：跟随全局 / 显式关闭 / 显式开启 */
export type CompileTriState = 'inherit' | 'off' | 'on';

/** 折叠态摘要行的单条开关取值 */
export interface CompileSwitchSummaryItem {
  key: string;
  labelKey: string;
  stateKey: string;
  sourceKey: string;
}

/**
 * 由已保存设置生成摘要行条目：只报有效值与来源，主开关附带覆盖来源；
 * 编辑未保存时保持稳定，不随草稿跳动。
 */
export function compileSwitchSummaryItems(
  current: AiKnowledgeCompileSettingsVo | null,
): CompileSwitchSummaryItem[] {
  if (!current) {
    return [];
  }
  const stateKeyOf = (enabled: boolean | null | undefined) =>
    enabled
      ? 'pages.ai.knowledge.compileStateOn'
      : 'pages.ai.knowledge.compileStateOff';
  return [
    {
      key: 'master',
      labelKey: 'pages.ai.knowledge.compileSwitchMaster',
      stateKey: stateKeyOf(current.compileEnabled),
      sourceKey: current.compileOverridden
        ? 'pages.ai.knowledge.compileSourceLibrary'
        : 'pages.ai.knowledge.compileSourceGlobal',
    },
    {
      key: 'graph',
      labelKey: 'pages.ai.knowledge.compileSwitchGraph',
      stateKey: stateKeyOf(current.graphEnabled),
      sourceKey: '',
    },
    {
      key: 'ontology',
      labelKey: 'pages.ai.knowledge.compileSwitchOntology',
      stateKey: stateKeyOf(current.ontologyEnabled),
      sourceKey: '',
    },
    {
      key: 'claims',
      labelKey: 'pages.ai.knowledge.compileSwitchClaims',
      stateKey: stateKeyOf(current.claimsEnabled),
      sourceKey: '',
    },
  ];
}

/**
 * 由后端「有效值 + 是否库级覆盖」还原三态选择；
 * 未设置覆盖时统一按「跟随全局」，避免把解析后的有效值误当成用户意图。
 */
export function resolveCompileTriState(
  overridden: boolean | null | undefined,
  enabled: boolean | null | undefined,
): CompileTriState {
  if (!overridden) {
    return 'inherit';
  }
  return enabled ? 'on' : 'off';
}

/** 三态回传：inherit 清除库级覆盖，on/off 写入显式值 */
export function compileTriStatePayload(state: CompileTriState): boolean | null {
  if (state === 'inherit') {
    return null;
  }
  return state === 'on';
}
