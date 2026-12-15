/** 技能选择卡片：业务工具 / 技能版本 / MCP 服务共用同一渲染结构 */
export interface SkillCard {
  description?: string;
  /** 技能已删除或不存在：仅允许取消勾选（移除绑定） */
  deleted?: boolean;
  /** 技能已停用：禁止作为新发布绑定，允许取消勾选 */
  disabled?: boolean;
  /** 可升级目标版本 ID（技能启用且有更新版本时） */
  latestVersionId?: string;
  /** 可升级目标版本号 */
  latestVersionNo?: number;
  /** 需角色授权但尚未授权：普通用户运行期不可见 */
  notGranted?: boolean;
  /** 所属技能资产 ID，用于同一技能只允许绑定一个版本 */
  skillId?: string;
  /** 已绑定版本落后于技能最新版本 */
  outdated?: boolean;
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
