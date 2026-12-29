/** 编译开关三态：跟随全局 / 显式关闭 / 显式开启 */
export type CompileTriState = 'inherit' | 'off' | 'on';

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
