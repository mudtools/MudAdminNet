/** 技能选择卡片：业务工具 / 技能包 / MCP 服务共用同一渲染结构 */
export interface SkillCard {
  description?: string;
  /** 需角色授权但尚未授权：普通用户运行期不可见 */
  notGranted?: boolean;
  subtitle?: string;
  title: string;
  /** 已保存但当前列表未返回的失效引用 */
  unavailable?: boolean;
  value: string;
}

export function matchesSkillKeyword(
  keyword: string,
  ...fields: (string | undefined)[]
): boolean {
  const query = keyword.trim().toLowerCase();
  if (!query) {
    return true;
  }
  return fields.some((field) => (field ?? '').toLowerCase().includes(query));
}
